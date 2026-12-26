// <copyright file="BotNavigator.Gathering.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The behavior of a bot which stays around a player, see <see cref="BotGathering"/>.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// The least distance to the player at which the bots arrive and stand around.
    /// </summary>
    private const int MinimumGatheringDistance = 4;

    /// <summary>
    /// The highest distance to the player at which the bots arrive and stand around.
    /// </summary>
    private const int MaximumGatheringDistance = 14;

    /// <summary>
    /// The distance to the player which the bots don't leave while they hunt.
    /// </summary>
    private const int GatheringRange = 30;

    /// <summary>
    /// The distance to the target of a stroll at which the bot has arrived.
    /// </summary>
    private const int StrollArrivalDistance = 2;

    /// <summary>
    /// The distance to the player up to which a bot walks there. From further away, it's teleported.
    /// </summary>
    private const int MaximumGatheringWalk = 2 * GatheringRange;

    /// <summary>
    /// The least time between two arrivals of a bot, e.g. when the player warps from floor to floor.
    /// </summary>
    private static readonly TimeSpan ArrivalCooldown = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a bot walks to a place around the player at most, before it chooses another one.
    /// </summary>
    private static readonly TimeSpan MaximumStroll = TimeSpan.FromSeconds(20);

    private BotGathering? _gathering;
    private Point? _strollTarget;
    private DateTime _strollEndUtc;
    private DateTime _nextStrollUtc;

    /// <summary>
    /// Gets a value indicating whether the bot stays around a player right now, or is about to go there.
    /// </summary>
    private bool IsGathering
        => this._player.Gathering is { HasGivenUp: false } order
           && DateTime.UtcNow >= order.ArriveAtUtc
           && (order.IsPlayerPresent || ReferenceEquals(this._player.CurrentMap, order.Map))
           && this._player.MarketShift is null
           && this._player.EventMeeting is null
           && !BotPartyHandler.HasHumanCompanion(this._player);

    /// <summary>
    /// Lets the bot stay around a player: it arrives near the player, hunts what it can hunt safely
    /// around there, and just moves about a little when there is nothing like that.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="inSafezone">Indicates whether the bot currently is in the safezone of the map.</param>
    /// <param name="isStuck">Indicates whether the bot didn't move for a while.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot stays around a player, so that its own routine has to wait.</returns>
    internal async ValueTask<bool> TryGatherAsync(GameMap map, bool inSafezone, bool isStuck, CancellationToken cancellationToken)
    {
        if (!this.IsGathering || this._player.Gathering is not { } order)
        {
            this._gathering = null;
            return false;
        }

        if (!ReferenceEquals(this._gathering, order))
        {
            this._gathering = order;
            this._strollTarget = null;
            this._player.HuntingSpot = null;
            this.AbandonErrands();
        }

        var center = order.Position;
        if (this.HasToArrive(map, order, center))
        {
            await this.ArriveAsync(order.Map, order.Player, MinimumGatheringDistance, MaximumGatheringDistance, center).ConfigureAwait(false);
            return true;
        }

        if (this._player.IsWalking && !isStuck)
        {
            return true;
        }

        var now = DateTime.UtcNow;
        if (this._strollTarget is { } target
            && (now >= this._strollEndUtc
                || this._player.GetDistanceTo(target) <= StrollArrivalDistance
                || !await this.TravelTowardAsync(map, target, cancellationToken).ConfigureAwait(false)))
        {
            this._strollTarget = null;
            this._hasDestination = false;
        }

        if (this._strollTarget is not null)
        {
            return true;
        }

        var isTooFar = this._player.GetDistanceTo(center) > GatheringRange;
        if (!isTooFar && ((!isStuck && !inSafezone && this.HasPreyNearby(map)) || now < this._nextStrollUtc))
        {
            return true;
        }

        // Looking for monsters takes a moment, so it's not done in every tick.
        this._nextStrollUtc = now + TimeSpan.FromSeconds(Rand.NextInt(3, 9));
        this._lastMoveUtc = now;
        if (!isTooFar && this.TryFindNearestMonsterGround(map, out var ground, center))
        {
            this.StartStroll(ground, now);
        }
        else if (isTooFar || Rand.NextRandomBool(40))
        {
            this.StartStroll(this.FindPlaceNearby(map, center, MinimumGatheringDistance, MaximumGatheringDistance), now);
        }
        else
        {
            // Stand around for a while.
        }

        return true;
    }

    /// <summary>
    /// Determines whether the bot has to warp to get to a player, because the player is on another map, far
    /// away, or on a part of the map which can't be reached by walking.
    /// </summary>
    private static bool IsOutOfReach(GameMap map, Point position, GameMap playerMap, Point playerPosition)
    {
        if (!ReferenceEquals(map, playerMap) || position.EuclideanDistanceTo(playerPosition) > MaximumGatheringWalk)
        {
            return true;
        }

        var regions = BotMapRegions.Get(map.Definition);
        var ownRegion = regions.GetRegion(position);
        var playerRegion = regions.GetRegion(playerPosition);
        return ownRegion != 0 && playerRegion != 0 && ownRegion != playerRegion;
    }

    private void StartStroll(Point? target, DateTime now)
    {
        this._strollTarget = target;
        this._strollEndUtc = now + MaximumStroll;
        if (target is { } destination)
        {
            this._destination = destination;
            this._hasDestination = true;
        }
    }

    private bool HasPreyNearby(GameMap map)
        => map.GetAttackablesInRange(this._player.Position, HuntingRange)
            .OfType<Monster>()
            .Any(monster => monster.IsAlive && !monster.IsAtSafezone() && monster.SummonedBy is null && CombatHandler.IsSafeTarget(this._player, monster.Definition));

    private bool HasToArrive(GameMap map, BotGathering order, Point center)
    {
        if (!order.IsPlayerPresent)
        {
            // The bot waits for the player to come back where it is.
            return false;
        }

        return IsOutOfReach(map, this._player.Position, order.Map, center);
    }

    /// <summary>
    /// Brings the bot to a player by a warp which costs nothing.
    /// </summary>
    private async ValueTask ArriveAsync(GameMap playerMap, Player player, int minimumDistance, int maximumDistance, Point center)
    {
        var now = this._timeProvider.GetUtcNow();
        if (now - this._lastWarpUtc < ArrivalCooldown && ReferenceEquals(this._player.CurrentMap, playerMap))
        {
            return;
        }

        var place = this.FindPlaceNearby(playerMap, center, minimumDistance, maximumDistance) ?? center;
        this._lastWarpUtc = now;
        this._strollTarget = null;
        this._hasDestination = false;
        this._travelPath = null;
        this._player.Logger.LogDebug("Bot '{Name}' comes to '{Player}' on map {Map}.", this._player.Name, player.Name, playerMap.Definition.Name);
        await this._player.WarpToAsync(new ExitGate { Map = playerMap.Definition, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false);
        await this.TryPersistCurrentMapAsync(this._player.CurrentMap?.Definition ?? playerMap.Definition).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds a place around the player at which no other player or bot stands. In a safezone only when
    /// the player is in one, too.
    /// </summary>
    private Point? FindPlaceNearby(GameMap map, Point center, int minimumDistance, int maximumDistance)
    {
        var takenPlaces = map.GetAttackablesInRange(center, maximumDistance)
            .OfType<Player>()
            .Where(player => !ReferenceEquals(player, this._player))
            .Select(player => player.Position)
            .ToList();
        return BotStandingPlace.TryFind(map, center, minimumDistance, maximumDistance, map.Terrain.SafezoneMap[center.X, center.Y], takenPlaces);
    }
}
