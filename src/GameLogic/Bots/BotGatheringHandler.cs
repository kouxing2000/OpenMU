// <copyright file="BotGatheringHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions;
using Nito.AsyncEx;

/// <summary>
/// Brings the bots of one game server to the players: all of them when a player calls them, or - if the
/// <see cref="BotConfiguration.FollowMode"/> says so - on their own to wherever the players stay.
/// </summary>
internal sealed class BotGatheringHandler
{
    /// <summary>
    /// How long a player has to be on a map, until the bots follow on their own.
    /// </summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long the bots wait for the player to come back, before they return to their own routine.
    /// </summary>
    private static readonly TimeSpan ReleaseDelay = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The time over which the arrivals of the bots are spread.
    /// </summary>
    private static readonly TimeSpan ArrivalSpread = TimeSpan.FromSeconds(30);

    private readonly IGameContext _gameContext;
    private readonly AsyncLock _lock = new();
    private readonly Dictionary<Player, (GameMap Map, DateTime SinceUtc)> _stays = new();
    private (Player Player, GameMap Map, DateTime? LeftUtc)? _call;
    private bool _isFollowing;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotGatheringHandler"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    public BotGatheringHandler(IGameContext gameContext)
    {
        this._gameContext = gameContext;
    }

    /// <summary>
    /// Gets the player who called the bots, or <c>null</c> if nobody did or the player left the place.
    /// </summary>
    public Player? Caller => this._call is { LeftUtc: null } call ? call.Player : null;

    /// <summary>
    /// Determines whether bots may come to the current place of the player: a normal map, no event, no
    /// running castle siege, and no map which is forbidden for bots.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if bots may come; otherwise, <c>false</c>.</returns>
    public static bool IsPlaceAllowed(Player player)
    {
        if (player.CurrentMap?.Definition is not { } map || player.CurrentMiniGame is not null)
        {
            return false;
        }

        var configuration = player.GameContext.Configuration;
        return BotFeaturePlugIn.GetConfiguration(player.GameContext)?.IsMapForbidden(map) != true
               && configuration.MiniGameDefinitions?.Any(definition => definition.Entrance?.Map?.Number == map.Number) != true
               && (configuration.CastleSiegeConfiguration?.CastleSiegeMapDefinition?.Number != map.Number
                   || CastleSiegeContextResolver.GetContext(player)?.IsEventRunning != true);
    }

    /// <summary>
    /// Calls all bots to the player. A call replaces the one before.
    /// </summary>
    /// <param name="player">The player who calls.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Which bots come, and which don't.</returns>
    public async ValueTask<BotGatheringResult> GatherAsync(Player player, DateTime now)
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (player.CurrentMap is not { } map || !IsPlaceAllowed(player))
        {
            return new BotGatheringResult(false, 0, 0, 0, 0);
        }

        this._call = (player, map, null);
        var bots = await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            // Also the bots which gave up get a new chance, because the player asks for them again.
            bot.Gathering = BotPartyHandler.HasHumanCompanion(bot) ? null : CreateOrder(player, map, BotFollowMode.Everyone, now);
        }

        var inPlayerParty = bots.Count(BotPartyHandler.HasHumanCompanion);
        var atWar = bots.Count(bot => bot.Gathering is not null && BotWarRules.IsAtWar(bot));
        var busy = bots.Count(bot => bot.Gathering is not null && !BotWarRules.IsAtWar(bot) && IsBusy(bot));
        var arrivals = BotPopulation.Get(this._gameContext) is { } population && BotFeaturePlugIn.GetConfiguration(this._gameContext) is { } configuration
            ? population.GetExpectedArrivals(configuration.BotsPerGathering)
            : 0;
        return new BotGatheringResult(true, bots.Count - inPlayerParty - atWar - busy + arrivals, atWar, inPlayerParty, busy);
    }

    /// <summary>
    /// Ends the call, so that the bots return to their own routine.
    /// </summary>
    /// <returns><c>true</c>, if there was a call.</returns>
    public async ValueTask<bool> ReleaseAsync()
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (this._call is null)
        {
            return false;
        }

        this._call = null;
        await this.ReleaseBotsAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Updates the orders of all bots, according to where the players are.
    /// </summary>
    /// <param name="mode">Which bots follow the players on their own.</param>
    /// <param name="now">The current time.</param>
    public async ValueTask UpdateAsync(BotFollowMode mode, DateTime now)
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (this._call is { } call)
        {
            this._call = call = call with { LeftUtc = IsAt(call.Player, call.Map) ? null : call.LeftUtc ?? now };
            if (call.LeftUtc is { } leftUtc && (mode != BotFollowMode.Off || now - leftUtc >= ReleaseDelay))
            {
                this._call = null;
                if (mode == BotFollowMode.Off)
                {
                    await this.ReleaseBotsAsync().ConfigureAwait(false);
                }
            }
        }

        if (this._call is { } activeCall)
        {
            await this.UpdateCalledBotsAsync(activeCall.Player, activeCall.Map, activeCall.LeftUtc is null, now).ConfigureAwait(false);
        }
        else if (mode != BotFollowMode.Off)
        {
            this._isFollowing = true;
            await this.UpdateFollowingBotsAsync(mode, now).ConfigureAwait(false);
        }
        else if (this._isFollowing)
        {
            // Following was just switched off.
            this._isFollowing = false;
            this._stays.Clear();
            await this.ReleaseBotsAsync().ConfigureAwait(false);
        }
        else
        {
            // Nobody called, and the bots don't follow on their own.
        }
    }

    private static bool IsAt(Player player, GameMap map)
        => ReferenceEquals(player.CurrentMap, map) && !player.PlayerState.CurrentState.IsDisconnectedOrFinished() && IsPlaceAllowed(player);

    private static bool IsBusy(OfflinePlayer bot)
        => bot.CurrentMiniGame is not null || bot.EventMeeting is not null || bot.MarketShift is not null;

    private static BotGathering CreateOrder(Player player, GameMap map, BotFollowMode mode, DateTime now)
        => new(player, map, mode, now + TimeSpan.FromMilliseconds(Rand.NextInt(0, (int)ArrivalSpread.TotalMilliseconds)));

    /// <summary>
    /// Determines whether the bot may go to the player like a player would - apart from the fare - and
    /// finds something to hunt there.
    /// </summary>
    private static bool IsStrongEnough(OfflinePlayer bot, GameMap map, IEnumerable<MonsterDefinition> monsters)
    {
        var definition = map.Definition;
        return (ReferenceEquals(bot.CurrentMap, map)
                || ((BotChatPlugIn.MayWarpTo(bot, definition) || definition.Number == bot.SelectedCharacter?.CharacterClass?.HomeMap?.Number)
                    && !definition.TryGetRequirementError(bot, out _)))
               && monsters.Any(monster => CombatHandler.IsSafeTarget(bot, monster));
    }

    /// <summary>
    /// Gets the monsters which can be reached on foot from the player, because the floors of a map like
    /// the Lost Tower differ a lot.
    /// </summary>
    private static List<MonsterDefinition> GetReachableMonsters(Player player, GameMap map)
    {
        const int range = BotMuHelperSettings.DefaultHuntingRange;
        var regions = BotMapRegions.Get(map.Definition);
        var region = regions.GetRegion(player.Position);
        return map.Definition.MonsterSpawns
            .Where(area => area.MonsterDefinition is { ObjectKind: NpcObjectKind.Monster }
                           && (region == 0 || regions.IsAreaWithin(area, [region], 2 * range, range)))
            .Select(area => area.MonsterDefinition!)
            .Distinct()
            .ToList();
    }

    private async ValueTask ReleaseBotsAsync()
    {
        foreach (var bot in await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false))
        {
            bot.Gathering = null;
        }
    }

    private async ValueTask UpdateCalledBotsAsync(Player player, GameMap map, bool isPlayerPresent, DateTime now)
    {
        foreach (var bot in await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false))
        {
            if (BotPartyHandler.HasHumanCompanion(bot))
            {
                bot.Gathering = null;
            }
            else if (isPlayerPresent && !(ReferenceEquals(bot.Gathering?.Player, player) && ReferenceEquals(bot.Gathering.Map, map)))
            {
                // E.g. a bot which just came into the game.
                bot.Gathering = CreateOrder(player, map, BotFollowMode.Everyone, now);
            }
            else
            {
                // It already has the order, or doesn't get one anymore.
            }
        }
    }

    private async ValueTask UpdateFollowingBotsAsync(BotFollowMode mode, DateTime now)
    {
        await this.UpdateStaysAsync(now).ConfigureAwait(false);
        var hosts = this._stays.Where(stay => now - stay.Value.SinceUtc >= SettleTime).ToDictionary(stay => stay.Key, stay => stay.Value.Map);
        var guests = hosts.Keys.ToDictionary(player => player, _ => 0);
        var bots = await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false);
        var freeBots = new List<OfflinePlayer>();
        foreach (var bot in bots)
        {
            if (BotPartyHandler.HasHumanCompanion(bot))
            {
                bot.Gathering = null;
            }
            else if (bot.Gathering is not { } order || order.Mode != mode)
            {
                freeBots.Add(bot);
            }
            else if (hosts.TryGetValue(order.Player, out var map))
            {
                order.PlayerLeftUtc = null;
                if (ReferenceEquals(map, order.Map))
                {
                    guests[order.Player]++;
                }
                else
                {
                    // The player went to another map.
                    freeBots.Add(bot);
                }
            }
            else if (this._stays.ContainsKey(order.Player))
            {
                // The player just changed the map; the bot follows as soon as it's clear that the player stays there.
                order.PlayerLeftUtc = null;
            }
            else
            {
                order.PlayerLeftUtc ??= now;
                if (hosts.Count > 0 || now - order.PlayerLeftUtc >= ReleaseDelay)
                {
                    freeBots.Add(bot);
                }
            }
        }

        var monsters = mode == BotFollowMode.Everyone ? [] : hosts.ToDictionary(host => host.Key, host => GetReachableMonsters(host.Key, host.Value));
        foreach (var bot in freeBots)
        {
            if (FindHost(bot) is { } host)
            {
                guests[host]++;
                bot.Gathering = CreateOrder(host, hosts[host], mode, now);
            }
            else
            {
                bot.Gathering = null;
            }
        }

        // Every player gets the same number of bots, so the one with the most gives some away.
        if (hosts.Count < 2)
        {
            return;
        }

        foreach (var bot in bots.Where(bot => bot.Gathering is { HasGivenUp: false } order && guests.ContainsKey(order.Player)))
        {
            var player = bot.Gathering!.Player;
            if (guests[player] == guests.Values.Max()
                && FindHost(bot) is { } host
                && guests[player] - guests[host] > 1)
            {
                guests[player]--;
                guests[host]++;
                bot.Gathering = CreateOrder(host, hosts[host], mode, now);
            }
        }

        Player? FindHost(OfflinePlayer bot) => guests
            .OrderBy(guest => guest.Value)
            .Select(guest => guest.Key)
            .FirstOrDefault(player => mode == BotFollowMode.Everyone || IsStrongEnough(bot, hosts[player], monsters[player]));
    }

    /// <summary>
    /// Notes since when each human player is on its map.
    /// </summary>
    private async ValueTask UpdateStaysAsync(DateTime now)
    {
        var humans = (await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(player => player is not OfflinePlayer
                             && player.SelectedCharacter is not null
                             && !player.PlayerState.CurrentState.IsDisconnectedOrFinished())
            .ToHashSet();
        foreach (var player in this._stays.Keys.Where(player => !humans.Contains(player)).ToList())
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

            if (!IsPlaceAllowed(player))
            {
                this._stays.Remove(player);
            }
            else if (!this._stays.TryGetValue(player, out var stay) || !ReferenceEquals(stay.Map, map))
            {
                this._stays[player] = (map, now);
            }
            else
            {
                // The player still is where it was.
            }
        }
    }
}
