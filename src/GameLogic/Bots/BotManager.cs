// <copyright file="BotManager.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Linq;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Manages the lifecycle of server-side bots.
/// </summary>
/// <remarks>
/// A bot reuses the connection-less <see cref="OfflinePlayer"/> together with its MU Helper AI,
/// but is spawned in a fully standalone way: the account is loaded fresh in the bot's own
/// persistence context (see <see cref="OfflinePlayer.InitializeAsync"/>), so there is no
/// cross-context attach of entities owned by another player - which is the root cause of the
/// known data-corruption issue of the <c>/offlevel</c> handover. Because each bot drives a
/// distinct character in its own context, several bots can animate different characters of the
/// same account at once (the shared account row is only attached, never modified).
/// </remarks>
public sealed class BotManager
{
    private readonly ConcurrentDictionary<string, BotPlayer> _bots = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets a snapshot of the currently active bots.
    /// </summary>
    public IReadOnlyCollection<BotPlayer> Bots => this._bots.Values.ToList();

    /// <summary>
    /// Gets the number of currently active bots, without taking a snapshot of them - the periodic task
    /// asks every second whether there is anything to stop.
    /// </summary>
    public int BotCount => this._bots.Count;

    /// <summary>
    /// Spawns a bot which drives a specific character of the given account.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="loginName">The login name of an existing account.</param>
    /// <param name="characterSlot">The character slot to drive; <c>null</c> drives the first character by slot.</param>
    /// <returns><c>true</c> if a bot was started; <c>false</c> if it could not be started or was already active.</returns>
    public ValueTask<bool> SpawnBotAsync(IGameContext gameContext, string loginName, byte? characterSlot = null)
        => this.SpawnBotAsync(gameContext, loginName, characterSlot, null);

    /// <summary>
    /// Stops and removes all currently active bots.
    /// </summary>
    /// <returns>The task.</returns>
    public async ValueTask StopAllAsync()
    {
        foreach (var key in this._bots.Keys.ToList())
        {
            if (this._bots.TryRemove(key, out var bot))
            {
                await StopAndDisposeAsync(bot, key, "shutdown").ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Determines whether the given character of the given account is currently animated by a bot.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="slot">The character slot.</param>
    public bool IsActive(string loginName, byte slot) => this._bots.ContainsKey(GetKey(loginName, slot));

    /// <summary>
    /// Finds the bot which animates the given character of the given account.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="slot">The character slot.</param>
    /// <returns>The bot, or <c>null</c> if it's not in the game.</returns>
    public BotPlayer? Find(string loginName, byte slot) => this._bots.GetValueOrDefault(GetKey(loginName, slot));

    /// <summary>
    /// Stops the bot like a regular logout. If it leads a party of bots, the party is broken up.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="reason">The reason, for the log.</param>
    public async ValueTask StopBotAsync(BotPlayer bot, string reason)
    {
        if (bot.Account?.LoginName is not { } loginName || bot.SelectedCharacter is not { } character)
        {
            return;
        }

        var key = GetKey(loginName, character.CharacterSlot);
        if (!this._bots.TryRemove(new(key, bot)))
        {
            return;
        }

        try
        {
            await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The party cleans up a disconnected member itself.
            bot.Logger.LogWarning(ex, "Bot '{Key}' couldn't leave its party ({Reason}).", key, reason);
        }

        await StopAndDisposeAsync(bot, key, reason).ConfigureAwait(false);
    }

    /// <summary>
    /// Stops one randomly chosen bot (used by the presence rotation, so the population ebbs and flows
    /// like a real player base). The bot leaves its party cleanly first, then disconnects - which also
    /// saves its progress, like a regular logout.
    /// </summary>
    /// <returns>The name of the stopped bot's character, or null if no bot was active.</returns>
    public async ValueTask<string?> StopRandomBotAsync()
    {
        var key = this._bots
            .Where(entry => CanLogOut(entry.Value))
            .Select(entry => entry.Key)
            .ToList()
            .SelectRandom();
        if (key is null || !this._bots.TryRemove(key, out var bot))
        {
            return null;
        }

        var name = bot.Name;
        if (bot.IsDisposed || bot.IsDisposing)
        {
            // Already torn down concurrently (e.g. by the server shutdown disconnecting it) -
            // nothing left to stop or dispose.
            return name;
        }

        try
        {
            if (bot.Party is { } party)
            {
                await party.KickMySelfAsync(bot).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // A failed party goodbye must not skip the stop below - the party cleans up a
            // disconnected member itself.
            bot.Logger.LogWarning(ex, "Bot '{Key}' couldn't leave its party for the presence rotation.", key);
        }

        await StopAndDisposeAsync(bot, key, "presence rotation").ConfigureAwait(false);
        return name;
    }

    /// <summary>
    /// Stops the given bot like a regular logout and immediately brings the same character back
    /// online - the ghost equivalent of a player relogging. Used after the master evolution: the
    /// master class's base attributes (master experience rate, master points per level) and the
    /// master level stat are only mounted when the character enters the world, so the class change
    /// must be followed by a fresh world entry before master experience can flow.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="bot">The bot to restart.</param>
    /// <returns><c>true</c> if the bot came back online.</returns>
    public async ValueTask<bool> RestartBotAsync(IGameContext gameContext, BotPlayer bot)
    {
        // Captured before the stop - the disposed bot loses its account and character.
        var loginName = bot.Account?.LoginName;
        var characterSlot = bot.SelectedCharacter?.CharacterSlot;
        if (loginName is null
            || characterSlot is not { } slot
            || !this._bots.TryRemove(GetKey(loginName, slot), out var removed))
        {
            return false;
        }

        if (removed.IsDisposed || removed.IsDisposing)
        {
            // Already torn down concurrently (e.g. by the server shutdown disconnecting it) - no
            // stop or dispose left to do, just bring the character back online.
            return await this.SpawnBotAsync(gameContext, loginName, slot).ConfigureAwait(false);
        }

        if (removed.Party is { } party)
        {
            try
            {
                await party.KickMySelfAsync(removed).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A failed party goodbye must not skip the stop below - the party cleans up a
                // disconnected member itself.
                removed.Logger.LogWarning(ex, "Bot '{Login}/{Slot}' couldn't leave its party for the restart.", loginName, slot);
            }
        }

        try
        {
            await removed.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The old instance may still be (partially) alive - put it back under management and
            // don't spawn a second player driving the same character (two persistence contexts
            // saving one character would be last-write-wins data loss). Retried on a later pass.
            removed.Logger.LogError(ex, "Error while stopping bot '{Login}/{Slot}' for a restart; keeping the old instance.", loginName, slot);
            this._bots.TryAdd(GetKey(loginName, slot), removed);
            return false;
        }

        // The stopped instance is done for good - release its persistence context and the tracked
        // account graph before the fresh one loads them again.
        try
        {
            await removed.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            removed.Logger.LogWarning(ex, "Error while disposing bot '{Login}/{Slot}' for a restart; spawning a fresh instance anyway.", loginName, slot);
        }

        return await this.SpawnBotAsync(gameContext, loginName, slot).ConfigureAwait(false);
    }

    /// <summary>
    /// Groups a share of the active bots into small hunting parties of level-wise similar characters.
    /// Members follow their leader, the elf heals the group, buffs are shared
    /// and the party experience bonus applies. The rest keeps hunting solo - and a bot on a market
    /// shift keeps selling (see <see cref="BotMarketShift"/>), and the companions stay free for the players.
    /// </summary>
    /// <param name="gameContext">The game context (provides the party manager).</param>
    /// <param name="excludedMaps">The maps on which the bots stay as they are.</param>
    public async ValueTask FormPartiesAsync(IGameContext gameContext, IReadOnlyCollection<GameMap> excludedMaps)
    {
        var candidates = this._bots.Values
            .Where(b => b.Party is null && !(b.CurrentMap is { } map && excludedMaps.Contains(map)) && b.Attributes is not null && b.MarketShift is null && b.GuildWarContext is null && b.SiegeOrder is null && !BotCompanions.IsCompanion(b))
            .OrderBy(BotResetHandler.GetEffectiveLevel)
            .ToList();

        var formation = BotPartyComposer.Compose(candidates);
        await CreatePartiesAsync(gameContext, formation.Parties).ConfigureAwait(false);
        this.LogWaitingBuffers(formation.UnplacedBuffers);
    }

    /// <summary>
    /// Determines whether the presence rotation may stop the bot. A guild master has to stay reachable for the
    /// requests of the players, a fighter for its war, and a member of a team for its leader. The companions and
    /// the regular teams wait for the players.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if nobody needs the bot.</returns>
    internal static bool CanLogOut(BotPlayer bot)
        => !IsIndispensable(bot) && bot.RegularLeaderName is null && !BotCompanions.IsCompanion(bot);

    /// <summary>
    /// Determines whether the bot has to stay in the game: as a guild master, a fighter or a member of a team.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if the bot has to stay.</returns>
    internal static bool IsIndispensable(BotPlayer bot)
        => bot.GuildStatus?.Position == GuildPosition.GuildMaster
           || bot is not { GuildWarContext: null, SiegeOrder: null, IsTeamMember: false };

    /// <summary>
    /// Creates parties of bots.
    /// </summary>
    /// <param name="gameContext">The game context (provides the party manager).</param>
    /// <param name="parties">The members of each party. The first one leads it.</param>
    internal static async ValueTask CreatePartiesAsync(IGameContext gameContext, IReadOnlyList<IReadOnlyList<OfflinePlayer>> parties)
    {
        foreach (var members in parties)
        {
            var party = gameContext.PartyManager.CreateParty();
            var added = 0;
            foreach (var member in members)
            {
                if (!await party.AddAsync(member).ConfigureAwait(false))
                {
                    break;
                }

                added++;
            }

            var leader = members[0];
            if (added < members.Count)
            {
                leader.Logger.LogWarning(
                    "Bot party around '{Leader}' lost {Missing} of {Count} members on join; they regroup on the next pass.",
                    leader.Name,
                    members.Count - added,
                    members.Count);
            }

            leader.Logger.LogDebug(
                "Formed bot party of {Count} around '{Leader}' (level {Level}).",
                added,
                leader.Name,
                BotResetHandler.GetEffectiveLevel(leader));
        }
    }

    /// <summary>
    /// Spawns a bot which drives a specific character of the given account, at the given place.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="loginName">The login name of an existing account.</param>
    /// <param name="characterSlot">The character slot to drive; <c>null</c> drives the first character by slot.</param>
    /// <param name="entrance">The place at which the bot enters the game; <c>null</c> for the one where it left.</param>
    /// <returns><c>true</c> if a bot was started; <c>false</c> if it could not be started or was already active.</returns>
    internal async ValueTask<bool> SpawnBotAsync(IGameContext gameContext, string loginName, byte? characterSlot, BotEntrance? entrance)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        var bot = new BotPlayer(gameContext);
        var added = false;
        string? key = null;
        try
        {
            // Load the account through the bot's OWN persistence context (no cross-context attach).
            var account = await bot.PersistenceContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            var character = characterSlot is { } slot
                ? account?.Characters.FirstOrDefault(c => c.CharacterSlot == slot)
                : account?.Characters.OrderBy(c => c.CharacterSlot).FirstOrDefault();
            if (account is null || character is null)
            {
                bot.Logger.LogWarning("Bot account '{LoginName}' (slot {Slot}) could not be loaded or has no character.", loginName, characterSlot);
                await bot.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            key = GetKey(loginName, character.CharacterSlot);
            if (!this._bots.TryAdd(key, bot))
            {
                // Already animating this character.
                await bot.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            added = true;

            // Provide AI settings so the bot actually hunts (a missing config means a single-tile range).
            bot.MuHelperSettings = new BotMuHelperSettings();
            bot.Entrance = entrance;
            bot.RegularLeaderName = await BotRegularTeam.FindLeaderNameAsync(gameContext, character.Id).ConfigureAwait(false);

            if (!await bot.InitializeAsync(loginName, character.Name).ConfigureAwait(false))
            {
                await this.RemoveAndDisposeAsync(key, bot).ConfigureAwait(false);
                return false;
            }

            BotSkillProgressionPlugIn.CatchUpPendingProgress(bot);

            bot.Logger.LogDebug("Bot started for account '{LoginName}', character '{Character}'.", loginName, character.Name);
            return true;
        }
        catch (Exception ex)
        {
            bot.Logger.LogError(ex, "Failed to spawn bot for account '{LoginName}' (slot {Slot}).", loginName, characterSlot);
            if (added && key is not null)
            {
                await this.RemoveAndDisposeAsync(key, bot).ConfigureAwait(false);
            }
            else
            {
                await bot.DisposeAsync().ConfigureAwait(false);
            }

            return false;
        }
    }

    private static string GetKey(string loginName, byte slot) => $"{loginName}/{slot}";

    /// <summary>
    /// Stops the bot like a regular logout (which saves its progress) and releases its resources.
    /// A stopped-but-not-disposed player keeps its persistence context - and with it the whole tracked
    /// account graph - alive; with the presence rotation stopping bots around the clock, that adds up
    /// to a leak. Mirrors the teardown of the <see cref="Offline.OfflinePlayerManager"/>: the removal
    /// from the game context normally happens through the disconnect event, and when the stop threw
    /// before it could raise that event, the disposal removes the bot as its own safety net (see
    /// <see cref="Player.DisposeAsyncCore"/>).
    /// </summary>
    private static async ValueTask StopAndDisposeAsync(BotPlayer bot, string key, string reason)
    {
        if (bot.IsDisposed || bot.IsDisposing)
        {
            // Already torn down concurrently (e.g. by the server shutdown disconnecting it) -
            // nothing left to stop or dispose.
            return;
        }

        try
        {
            await bot.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            bot.Logger.LogError(ex, "Error while stopping bot '{Key}' ({Reason}).", key, reason);
        }
        finally
        {
            try
            {
                await bot.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Disposal must not fail the teardown - e.g. Npgsql throws when the underlying
                // connection is still opening while it is being closed during a shutdown race.
                bot.Logger.LogWarning(ex, "Error while disposing bot '{Key}' ({Reason}).", key, reason);
            }
        }
    }

    private void LogWaitingBuffers(IReadOnlyList<OfflinePlayer> waitingBuffers)
    {
        foreach (var buffer in waitingBuffers)
        {
            buffer.Logger.LogDebug("Buffer '{Name}' found no party and hunts solo.", buffer.Name);
        }
    }

    /// <summary>
    /// Drops a bot which never got as far as playing. It was already added to the game context if its
    /// initialization failed after <see cref="Player.SetSelectedCharacterAsync"/> was reached, and it is
    /// never disconnected on this path - the disposal takes it out of the player list (see
    /// <see cref="Player.DisposeAsyncCore"/>).
    /// </summary>
    /// <param name="key">The key of the bot.</param>
    /// <param name="bot">The bot to drop.</param>
    private async ValueTask RemoveAndDisposeAsync(string key, BotPlayer bot)
    {
        this._bots.TryRemove(key, out _);
        await bot.DisposeAsync().ConfigureAwait(false);
    }
}
