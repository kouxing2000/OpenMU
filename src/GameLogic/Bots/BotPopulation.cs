// <copyright file="BotPopulation.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Threading;
using Microsoft.Extensions.Logging;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Keeps only the bots in the game which somebody can meet or needs, if this is configured
/// (<see cref="BotConfiguration.PopulationOnDemand"/>): some around each player, the regular teams of the
/// players who are in the game, and who takes part in a battle, a match or an event. The masters of the bot guilds
/// always stay, because the guilds can only be asked for a war or an alliance as long as they are there.
/// All others are just known by what is written in their roster entry.
/// </summary>
internal sealed class BotPopulation
{
    /// <summary>
    /// How long a player has to stay at a place until bots come, so that nobody comes to a place where the player just passes through.
    /// </summary>
    internal static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a bot stays in the game after nobody needs it anymore. It may go to town in the meantime.
    /// </summary>
    internal static readonly TimeSpan LeaveDelay = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The highest number of bots which come to a player per update, so that not all of them appear at once.
    /// </summary>
    private const int ArrivalsPerUpdate = 2;

    /// <summary>
    /// The same for the bots which were called by the player.
    /// </summary>
    private const int CalledArrivalsPerUpdate = 6;

    /// <summary>
    /// The highest number of bots which leave the game per update.
    /// </summary>
    private const int DeparturesPerUpdate = 3;

    /// <summary>
    /// How many more bots than wanted may be around a player.
    /// </summary>
    private const int ToleratedSurplus = 5;

    /// <summary>
    /// The least distance to a player at which a bot may disappear.
    /// </summary>
    private const int OutOfSightDistance = 20;

    /// <summary>
    /// The number of bots which enter the game at the same time.
    /// </summary>
    private const int ParallelArrivals = 4;

    /// <summary>
    /// How long a bot doesn't return to the place of a player which it left on its own.
    /// </summary>
    private static readonly TimeSpan StayAwayTime = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How long the bots without a guild stay after the start of the server, to found guilds or to be assigned to one.
    /// </summary>
    private static readonly TimeSpan FoundingTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The time between two checks whether the guild masters are there.
    /// </summary>
    private static readonly TimeSpan MasterCheckInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long to wait at most until the bots which just came know their guild.
    /// </summary>
    private static readonly TimeSpan MaximumGuildWait = TimeSpan.FromSeconds(3);

    private readonly IGameContext _gameContext;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<(string LoginName, byte Slot), BotRosterEntry> _roster = new();
    private readonly Dictionary<Player, (BotPlace Place, DateTime SinceUtc)> _stays = new();
    private int _isUpdating;
    private DateTime _foundingEndUtc;
    private DateTime _nextMasterCheckUtc;
    private DateTime _lastUpdateUtc;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotPopulation"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="manager">The manager of the bots.</param>
    /// <param name="logger">The logger.</param>
    public BotPopulation(IGameContext gameContext, BotManager manager, ILogger logger)
    {
        this._gameContext = gameContext;
        this.Manager = manager;
        this._logger = logger;
        this.IsShuttingDown = () => gameContext is GameContext context && BotFeaturePlugIn.IsServerShuttingDown(context);
    }

    /// <summary>
    /// Gets the manager of the bots which are in the game.
    /// </summary>
    public BotManager Manager { get; }

    /// <summary>
    /// Gets or sets the function which determines whether the server is shutting down, so that nobody may come anymore.
    /// </summary>
    public Func<bool> IsShuttingDown { get; set; }

    /// <summary>
    /// Gets a value indicating whether the bots are known.
    /// </summary>
    public bool IsLoaded { get; private set; }

    /// <summary>
    /// Gets what is known about all bots.
    /// </summary>
    public IReadOnlyCollection<BotRosterEntry> Roster => this._roster.Values.ToList();

    /// <summary>
    /// Gets or sets a value indicating whether bots came to a player since this was reset, so that they may form parties.
    /// </summary>
    public bool HasNewGuests { get; set; }

    /// <summary>
    /// Gets the population of the game server.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The population, or <c>null</c> if all bots are in the game anyway.</returns>
    public static BotPopulation? Get(IGameContext gameContext)
        => BotFeaturePlugIn.GetPopulation(gameContext) is { IsLoaded: true } population ? population : null;

    /// <summary>
    /// Reads the characters of the accounts. The ones which are known already stay as they are.
    /// </summary>
    /// <param name="loginNames">The login names of the accounts.</param>
    /// <param name="charactersPerAccount">The number of characters which are used of each account, except for those of the companions.</param>
    /// <param name="now">The current time.</param>
    public async ValueTask LoadAsync(IEnumerable<string> loginNames, int charactersPerAccount, DateTime now)
    {
        var guildServer = (this._gameContext as IGameServerContext)?.GuildServer;
        foreach (var loginName in loginNames.Distinct().ToList())
        {
            // One context per account, so that the accounts don't stay in the memory.
            using var context = this._gameContext.PersistenceContextProvider.CreateNewPlayerContext(this._gameContext.Configuration);
            if (await context.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false) is not { } account)
            {
                continue;
            }

            foreach (var character in account.Characters)
            {
                var key = (account.LoginName, character.CharacterSlot);
                if (this._roster.ContainsKey(key)
                    || (character.CharacterSlot >= charactersPerAccount && !BotCompanions.IsCompanion(account.LoginName)))
                {
                    continue;
                }

                var entry = BotRosterEntry.Create(account, character);
                entry.RegularLeaderName = await BotRegularTeam.FindLeaderNameAsync(this._gameContext, character.Id).ConfigureAwait(false);
                entry.GuildPosition = guildServer is null ? GuildPosition.Undefined : await guildServer.GetGuildPositionAsync(character.Id).ConfigureAwait(false);
                this._roster.TryAdd(key, entry);
            }
        }

        if (!this.IsLoaded)
        {
            this._foundingEndUtc = now + FoundingTime;
            this.IsLoaded = true;
        }
    }

    /// <summary>
    /// Forgets all bots, e.g. because their accounts are going to be deleted.
    /// </summary>
    public void Clear()
    {
        this.IsLoaded = false;
        this._roster.Clear();
        this._stays.Clear();
    }

    /// <summary>
    /// Brings the bots into the game which are needed even when nobody plays: the guild masters, and at first also the
    /// bots which didn't join a guild yet.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The number of bots which came.</returns>
    public async ValueTask<int> BringPermanentBotsAsync(DateTime now)
    {
        this._nextMasterCheckUtc = now + MasterCheckInterval;
        var bots = await this.BringAsync(this.GetAbsentEntries().Where(entry => entry.GuildPosition == GuildPosition.GuildMaster || this.IsFounding(entry, now)).ToList()).ConfigureAwait(false);
        return bots.Count;
    }

    /// <summary>
    /// Brings bots to the players, and lets the ones go which nobody needs anymore.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="caller">The player who called the bots, if there is one (see <see cref="BotGatheringHandler"/>).</param>
    /// <param name="now">The current time.</param>
    public async ValueTask UpdateAsync(BotConfiguration configuration, Player? caller, DateTime now)
    {
        // The timer fires every second, and doesn't wait for the previous run.
        if (!this.IsLoaded || Interlocked.CompareExchange(ref this._isUpdating, 1, 0) != 0)
        {
            return;
        }

        try
        {
            this._lastUpdateUtc = now;
            if (now >= this._nextMasterCheckUtc)
            {
                await this.BringPermanentBotsAsync(now).ConfigureAwait(false);
            }

            var humans = await this.GetHumansAsync().ConfigureAwait(false);
            this.UpdateStays(humans, now);
            this.UpdateNeeds(humans, now);
            await this.SendAwayAsync(now).ConfigureAwait(false);
            await this.InviteAsync(configuration, caller, now).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref this._isUpdating, 0);
        }
    }

    /// <summary>
    /// Gets the bots which aren't in the game, as candidates for the team of a player.
    /// </summary>
    /// <returns>The candidates.</returns>
    public async ValueTask<IReadOnlyList<BotCandidate>> GetAbsentCandidatesAsync()
    {
        var camps = await this.GetCampsByNameAsync().ConfigureAwait(false);
        return this.GetAbsentEntries()
            .Select(entry => BotCandidate.Create(entry, camps.TryGetValue(entry.Name, out var camp) ? camp : null))
            .ToList();
    }

    /// <summary>
    /// Gets the number of bots which come when a player calls all of them.
    /// </summary>
    /// <param name="maximum">The highest number of bots which come to a call.</param>
    /// <returns>The number of bots which aren't in the game yet.</returns>
    public int GetExpectedArrivals(int maximum)
        => Math.Clamp(maximum - this.Manager.BotCount, 0, this.GetAbsentEntries().Count(IsFree));

    /// <summary>
    /// Brings a bot into the game, next to a player.
    /// </summary>
    /// <param name="entry">The bot.</param>
    /// <param name="player">The player.</param>
    /// <returns>The bot, or <c>null</c> if it couldn't come.</returns>
    public async ValueTask<BotPlayer?> BringToAsync(BotRosterEntry entry, Player player)
    {
        const int minimumDistance = 2;
        const int maximumDistance = 5;
        BotEntrance? entrance = null;
        if (player.CurrentMap is { } map
            && BotGatheringHandler.IsPlaceAllowed(player)
            && BotStandingPlace.TryFind(map, player.Position, minimumDistance, maximumDistance, map.Terrain.SafezoneMap[player.Position.X, player.Position.Y]) is { } position)
        {
            entrance = new BotEntrance(map.Definition, position);
        }

        return (await this.BringAsync([entry], _ => entrance).ConfigureAwait(false)).FirstOrDefault();
    }

    /// <summary>
    /// Brings a bot into the game by the name of its character.
    /// </summary>
    /// <param name="name">The name of the character.</param>
    public async ValueTask BringByNameAsync(string name)
    {
        if (this.GetAbsentEntries().FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) is { } entry)
        {
            await this.BringAsync([entry]).ConfigureAwait(false);
            await this.WaitForGuildsAsync([entry]).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Brings the most suitable members of some guilds into the game. They are counted together with the
    /// ones which already are there.
    /// </summary>
    /// <typeparam name="TKey">The type of the key.</typeparam>
    /// <param name="guildIds">The identifiers of the guilds.</param>
    /// <param name="count">The wanted number of members.</param>
    /// <param name="getKey">Gets the key by which the members are sorted. The ones with the lowest key come first.</param>
    /// <returns>The number of bots which came.</returns>
    public async ValueTask<int> BringGuildMembersAsync<TKey>(IReadOnlyCollection<uint> guildIds, int count, Func<BotRosterEntry, TKey> getKey)
    {
        if (count <= 0)
        {
            return 0;
        }

        var names = await this.GetMemberNamesAsync(guildIds).ConfigureAwait(false);
        var absent = this._roster.Values
            .Where(entry => names.Contains(entry.Name))
            .OrderBy(getKey)
            .Take(count)
            .Where(this.IsAbsent)
            .ToList();
        await this.BringAsync(absent).ConfigureAwait(false);
        await this.WaitForGuildsAsync(absent).ConfigureAwait(false);
        return absent.Count;
    }

    /// <summary>
    /// Gets the levels of the members of a guild, also of the ones which aren't in the game.
    /// </summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>The levels of the bots.</returns>
    public async ValueTask<IReadOnlyList<int>> GetGuildLevelsAsync(uint guildId)
    {
        var names = await this.GetMemberNamesAsync([guildId]).ConfigureAwait(false);
        return this._roster.Values.Where(entry => names.Contains(entry.Name)).Select(entry => entry.Level).ToList();
    }

    /// <summary>
    /// Brings the bots with the most similar level into the game.
    /// </summary>
    /// <param name="level">The level.</param>
    /// <param name="count">The wanted number of bots.</param>
    public async ValueTask BringSimilarBotsAsync(int level, int count)
        => await this.BringAsync(this.GetAbsentEntries().Where(IsFree).OrderBy(entry => Math.Abs(entry.Level - level)).Take(count).ToList()).ConfigureAwait(false);

    /// <summary>
    /// Releases a bot from the regular team of a player, see <see cref="BotRegularTeam.Release"/>.
    /// </summary>
    /// <param name="leaderName">The name of the character of the player.</param>
    /// <param name="botName">The name of the bot.</param>
    public void Release(string leaderName, string botName)
    {
        if (this._roster.Values.FirstOrDefault(entry => entry.Name == botName) is { } entry && entry.RegularLeaderName == leaderName)
        {
            entry.RegularLeaderName = null;
            entry.FormerRegularLeaderName = leaderName;
        }
    }

    /// <summary>
    /// Determines whether the bot isn't reserved for the regular team of a player.
    /// </summary>
    private static bool IsFree(BotRosterEntry entry) => entry.RegularLeaderName is null;

    /// <summary>
    /// Determines whether the bot does something which it has to finish.
    /// </summary>
    private static bool IsEngaged(BotPlayer bot)
        => BotManager.IsIndispensable(bot)
           || bot is { SoccerMatch: not null } or { CurrentMiniGame: not null } or { EventMeeting: not null } or { MarketShift: not null } or { DuelRoom: not null } or { Gathering.HasGivenUp: false }
           || BotPartyHandler.HasHumanCompanion(bot);

    private bool IsAbsent(BotRosterEntry entry) => !this.Manager.IsActive(entry.LoginName, entry.Slot);

    private IEnumerable<BotRosterEntry> GetAbsentEntries() => this._roster.Values.Where(this.IsAbsent);

    private BotRosterEntry? FindEntry(BotPlayer bot)
        => bot.Account is { LoginName: { } loginName } && bot.SelectedCharacter is { } character && this._roster.TryGetValue((loginName, character.CharacterSlot), out var entry)
            ? entry
            : null;

    private bool IsFounding(BotRosterEntry entry, DateTime now)
        => entry is { GuildPosition: GuildPosition.Undefined, IsCompanion: false } && now < this._foundingEndUtc && BotCamps.Get(this._gameContext) is not null;

    private async ValueTask<List<Player>> GetHumansAsync()
        => (await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(player => player is not OfflinePlayer
                             && player.SelectedCharacter is not null
                             && !player.PlayerState.CurrentState.IsDisconnectedOrFinished())
            .ToList();

    /// <summary>
    /// Notes since when each player is at its place.
    /// </summary>
    private void UpdateStays(List<Player> humans, DateTime now)
    {
        foreach (var player in this._stays.Keys.Except(humans).ToList())
        {
            this._stays.Remove(player);
        }

        foreach (var player in humans)
        {
            if (player.CurrentMap is not { } map)
            {
                // The player is just changing the map.
                continue;
            }

            var place = BotPlace.Create(map, player.Position);
            if (!BotGatheringHandler.IsPlaceAllowed(player))
            {
                this._stays.Remove(player);
            }
            else if (!this._stays.TryGetValue(player, out var stay) || !stay.Place.Contains(map.Definition.Number, player.Position))
            {
                this._stays[player] = (place, now);
            }
            else
            {
                // The player still is where it was.
            }
        }
    }

    /// <summary>
    /// Notes which bots are needed, and at which place.
    /// </summary>
    private void UpdateNeeds(List<Player> humans, DateTime now)
    {
        var humanNames = humans.Select(player => player.Name).ToHashSet();
        var places = this._stays.Values.Select(stay => stay.Place).Distinct().ToList();
        foreach (var bot in this.Manager.Bots)
        {
            if (this.FindEntry(bot) is not { } entry)
            {
                continue;
            }

            entry.Update(bot);
            if (IsEngaged(bot) || (entry.RegularLeaderName is { } leaderName && humanNames.Contains(leaderName)) || this.IsFounding(entry, now))
            {
                entry.NeededUtc = now;
                entry.Place = null;
            }
            else if (places.FirstOrDefault(place => place.Contains(entry.MapNumber, entry.Position)) is { } place)
            {
                entry.NeededUtc = now;
                entry.Place = place;
            }
            else
            {
                // Maybe it just goes to town and comes back.
            }
        }
    }

    private async ValueTask SendAwayAsync(DateTime now)
    {
        var leaving = this.Manager.Bots
            .Select(bot => (Bot: bot, Entry: this.FindEntry(bot)))
            .Where(bot => bot.Entry is { } entry && now - entry.NeededUtc >= LeaveDelay)
            .OrderBy(bot => bot.Entry!.NeededUtc)
            .Take(DeparturesPerUpdate)
            .ToList();
        foreach (var (bot, entry) in leaving)
        {
            if (entry!.Place is { } place && this._stays.Values.Any(stay => stay.Place == place))
            {
                // It left the player on its own, so somebody else takes its place.
                entry.LeftMapNumber = place.Map.Definition.Number;
                entry.StaysAwayUntilUtc = now + StayAwayTime;
            }

            await this.SendAwayAsync(bot, entry).ConfigureAwait(false);
        }
    }

    private async ValueTask SendAwayAsync(BotPlayer bot, BotRosterEntry entry)
    {
        if (IsEngaged(bot))
        {
            // Somebody just needed it.
            return;
        }

        entry.Update(bot);
        entry.Place = null;
        await this.Manager.StopBotAsync(bot, "no player is around").ConfigureAwait(false);
    }

    /// <summary>
    /// Brings the wanted number of bots to each player. Players at the same place share them.
    /// </summary>
    private async ValueTask InviteAsync(BotConfiguration configuration, Player? caller, DateTime now)
    {
        var bots = this.Manager.Bots.Select(bot => (Bot: bot, Entry: this.FindEntry(bot))).Where(bot => bot.Entry is not null).ToList();
        if (caller is not null)
        {
            var missing = Math.Min(CalledArrivalsPerUpdate, configuration.BotsPerGathering - this.Manager.BotCount);
            await this.BringSimilarBotsAsync(caller.Level, missing).ConfigureAwait(false);
        }

        foreach (var stays in this._stays.Where(stay => now - stay.Value.SinceUtc >= SettleTime && !ReferenceEquals(stay.Key, caller)).GroupBy(stay => stay.Value.Place).ToList())
        {
            var place = stays.Key;
            var guests = bots.Where(bot => bot.Entry!.Place == place).ToList();
            var missing = configuration.BotsPerPlayerMap - guests.Count;
            if (missing > 0)
            {
                await this.InviteAsync(place, stays.First().Key, guests.Select(guest => guest.Bot).ToList(), Math.Min(missing, ArrivalsPerUpdate), now).ConfigureAwait(false);
            }
            else if (-missing > ToleratedSurplus
                     && guests.FirstOrDefault(guest => IsOutOfSight(guest.Bot, stays.Select(stay => stay.Key))) is { Bot: { } bot, Entry: { } entry })
            {
                await this.SendAwayAsync(bot, entry).ConfigureAwait(false);
            }
            else
            {
                // There are enough of them.
            }
        }

        static bool IsOutOfSight(BotPlayer bot, IEnumerable<Player> players)
            => players.All(player => !ReferenceEquals(player.CurrentMap, bot.CurrentMap) || player.GetDistanceTo(bot) > OutOfSightDistance);
    }

    private async ValueTask InviteAsync(BotPlace place, Player player, IReadOnlyCollection<BotPlayer> guests, int count, DateTime now)
    {
        var camps = BotCamps.Get(this._gameContext);
        var campsByName = await this.GetCampsByNameAsync().ConfigureAwait(false);
        var ownCamp = camps?.GetCamp(player) ?? BotCamp.Ally;
        var rivals = guests.Count(guest => camps?.GetCamp(guest) is { } camp && camp != ownCamp);
        var mapNumber = place.Map.Definition.Number;
        var absentBots = this.GetAbsentEntries()
            .Where(entry => IsFree(entry)
                            && entry.GuildPosition != GuildPosition.GuildMaster
                            && !(entry.LeftMapNumber == mapNumber && now < entry.StaysAwayUntilUtc))
            .Select(entry => (entry, campsByName.TryGetValue(entry.Name, out var camp) ? camp : (BotCamp?)null));
        var picked = BotGuestPicker.Pick(absentBots, place, player.Level, ownCamp, rivals, guests.Count - rivals, count);
        var bots = await this.BringAsync(
            picked,
            entry => place.Contains(entry.MapNumber, entry.Position)
                ? null
                : place.FindHuntingGround() is { } ground
                    ? new BotEntrance(place.Map.Definition, ground)
                    : null).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            // It doesn't go to a better map right away, but keeps the player company.
            bot.GuestOnMap = place.Map.Definition;
            if (this.FindEntry(bot) is { } entry)
            {
                entry.Place = place;
            }
        }

        this.HasNewGuests |= bots.Count > 0;
    }

    /// <summary>
    /// Gets the names of all members of the guilds.
    /// </summary>
    private async ValueTask<HashSet<string>> GetMemberNamesAsync(IEnumerable<uint> guildIds)
    {
        var names = new HashSet<string>();
        if ((this._gameContext as IGameServerContext)?.GuildServer is not { } guildServer)
        {
            return names;
        }

        foreach (var guildId in guildIds)
        {
            names.UnionWith((await guildServer.GetGuildListAsync(guildId).ConfigureAwait(false)).Select(member => member.PlayerName).OfType<string>());
        }

        return names;
    }

    /// <summary>
    /// Gets the camps of the members of the guilds.
    /// </summary>
    private async ValueTask<Dictionary<string, BotCamp>> GetCampsByNameAsync()
    {
        var result = new Dictionary<string, BotCamp>();
        if (BotCamps.Get(this._gameContext) is not { } camps || (this._gameContext as IGameServerContext)?.GuildServer is not { } guildServer)
        {
            return result;
        }

        foreach (var guildId in camps.Guilds.Select(guild => guild.Id).Append(camps.AllyLeaderGuildId).Where(id => id != 0))
        {
            if (camps.GetCamp(guildId) is not { } camp)
            {
                continue;
            }

            foreach (var name in (await guildServer.GetGuildListAsync(guildId).ConfigureAwait(false)).Select(member => member.PlayerName).OfType<string>())
            {
                result[name] = camp;
            }
        }

        return result;
    }

    private async ValueTask<IReadOnlyList<BotPlayer>> BringAsync(IReadOnlyCollection<BotRosterEntry> entries, Func<BotRosterEntry, BotEntrance?>? getEntrance = null)
    {
        if (entries.Count == 0 || this.IsShuttingDown())
        {
            return [];
        }

        var now = DateTime.UtcNow;
        var neededUtc = now > this._lastUpdateUtc ? now : this._lastUpdateUtc;
        await Parallel.ForEachAsync(
            entries,
            new ParallelOptions { MaxDegreeOfParallelism = ParallelArrivals },
            async (entry, _) =>
            {
                entry.NeededUtc = neededUtc;
                entry.Place = null;
                await this.Manager.SpawnBotAsync(this._gameContext, entry.LoginName, entry.Slot, getEntrance?.Invoke(entry)).ConfigureAwait(false);
            }).ConfigureAwait(false);
        var bots = entries.Select(entry => this.Manager.Find(entry.LoginName, entry.Slot)).OfType<BotPlayer>().ToList();
        this._logger.LogDebug("{Count} of {Requested} bots came into the game, {Total} are there now.", bots.Count, entries.Count, this.Manager.BotCount);
        return bots;
    }

    /// <summary>
    /// Waits until the bots know their guild. The guild server tells them a moment after they entered the game.
    /// </summary>
    private async ValueTask WaitForGuildsAsync(IReadOnlyCollection<BotRosterEntry> entries)
    {
        var members = entries
            .Where(entry => entry.GuildPosition != GuildPosition.Undefined)
            .Select(entry => this.Manager.Find(entry.LoginName, entry.Slot))
            .OfType<BotPlayer>()
            .ToList();
        var end = DateTime.UtcNow + MaximumGuildWait;
        while (members.Exists(member => member.GuildStatus is null) && DateTime.UtcNow < end)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }
    }
}
