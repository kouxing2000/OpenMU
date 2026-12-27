// <copyright file="BotPartyMatcher.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;
using Nito.AsyncEx;

/// <summary>
/// Lets the bots around a player go along like the player does (see <see cref="BotConfiguration.EqualFights"/>): when
/// the player has a party, the bots on the same map form parties of the same size. When the player is alone, they
/// are alone, too.
/// </summary>
internal sealed class BotPartyMatcher
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    private readonly IGameContext _gameContext;
    private readonly AsyncLock _lock = new();
    private DateTime _nextUpdateUtc;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotPartyMatcher"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    public BotPartyMatcher(IGameContext gameContext)
    {
        this._gameContext = gameContext;
    }

    /// <summary>
    /// Gets the maps on which players are, except of those in an event.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The maps with the number of members in the biggest party of a player, which is 1 for a player without a party.</returns>
    public static async ValueTask<Dictionary<GameMap, (Player Player, int PartySize)>> GetMapsOfPlayersAsync(IGameContext gameContext)
        => (await gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(player => player is { SelectedCharacter: not null, CurrentMap: not null, CurrentMiniGame: null } and not OfflinePlayer
                             && !player.PlayerState.CurrentState.IsDisconnectedOrFinished())
            .Select(player => (Player: player, PartySize: player.Party?.PartyList.Count ?? 1))
            .GroupBy(entry => entry.Player.CurrentMap!)
            .ToDictionary(entries => entries.Key, entries => entries.MaxBy(entry => entry.PartySize));

    /// <summary>
    /// Updates the parties of the bots on the maps of the players.
    /// </summary>
    /// <param name="now">The current time.</param>
    public async ValueTask UpdateAsync(DateTime now)
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (now < this._nextUpdateUtc)
        {
            return;
        }

        this._nextUpdateUtc = now + Interval;
        var maps = await GetMapsOfPlayersAsync(this._gameContext).ConfigureAwait(false);
        if (maps.Count == 0)
        {
            return;
        }

        var bots = (await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false))
            .Where(bot => !bot.IsTeamMember && BotPartyHandler.IsAvailable(bot) && !BotFight.IsFighting(bot, now))
            .ToLookup(bot => bot.CurrentMap);
        foreach (var (map, (player, partySize)) in maps)
        {
            // The rivals of the player have to stick together to be opponents of the same number.
            foreach (var camp in bots[map].GroupBy(bot => BotPvpRules.AreRivals(bot, player)).ToList())
            {
                await this.MatchAsync(camp.ToList(), partySize).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Composes parties of the same size out of bots with similar levels, each with a healer as far as there are some.
    /// </summary>
    private static List<List<OfflinePlayer>> Compose(IReadOnlyCollection<OfflinePlayer> bots, int partySize)
    {
        var byLevel = bots.OrderBy(BotResetHandler.GetEffectiveLevel).ToLookup(BotBuild.IsSupportElf);
        var healers = new Queue<OfflinePlayer>(byLevel[true]);
        var others = new Queue<OfflinePlayer>(byLevel[false]);
        var parties = new List<List<OfflinePlayer>>();
        for (var i = 0; i < bots.Count / partySize; i++)
        {
            var party = new List<OfflinePlayer>();
            while (party.Count < partySize)
            {
                var isHealerNext = others.Count == 0 || (party.Count == partySize - 1 && healers.Count > 0 && !party.Exists(BotBuild.IsSupportElf));
                party.Add((isHealerNext ? healers : others).Dequeue());
            }

            parties.Add(party);
        }

        return parties;
    }

    private async ValueTask MatchAsync(IReadOnlyCollection<OfflinePlayer> bots, int partySize)
    {
        foreach (var bot in bots)
        {
            // A party which waits for a disconnected player stays as it is.
            if (bot.Party is { } party
                && party.PartyList.All(member => member is OfflinePlayer)
                && (partySize == 1 || party.PartyList.Count != partySize || !party.PartyList.All(bots.Contains)))
            {
                await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
            }
        }

        if (partySize > 1)
        {
            await BotManager.CreatePartiesAsync(this._gameContext, Compose(bots.Where(bot => bot.Party is null).ToList(), partySize)).ConfigureAwait(false);
        }
    }
}
