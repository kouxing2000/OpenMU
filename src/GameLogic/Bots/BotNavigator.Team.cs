// <copyright file="BotNavigator.Team.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.GameLogic.MiniGames;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The behavior of a bot in the team of a player, see <see cref="BotTeamHandler"/>.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// The least distance to the leader at which a member of the team arrives.
    /// </summary>
    private const int MinimumTeamDistance = MinimumFollowerDistance;

    /// <summary>
    /// The highest distance to the leader at which a member of the team arrives.
    /// </summary>
    private const int MaximumTeamDistance = MaximumFollowerDistance;

    /// <summary>
    /// How far a member of the team stays away from its leader in an event, as long as it doesn't fight at
    /// close quarters. It's less than the range of the ranged attacks, so that everybody keeps moving
    /// forward with the leader instead of shooting from the entrance.
    /// </summary>
    private const int TeamEventDistance = MaximumFollowerDistance;

    /// <summary>
    /// The distance to an opponent within which a member of the team fights at close quarters, so that it may
    /// be further away from its leader than <see cref="TeamEventDistance"/>.
    /// </summary>
    private const int CloseQuartersDistance = 2;

    /// <summary>
    /// How far a member of the team runs ahead of its leader when it charges through the Blood Castle. It's
    /// about what the player sees on the screen, so that the team clears the way, but doesn't leave alone.
    /// </summary>
    private const int TeamChargeDistance = 16;

    /// <summary>
    /// The distance at which a charging member of the team starts to attack the gate, or the statue.
    /// </summary>
    private const int ObjectiveDistance = 3;

    /// <summary>
    /// The radius in which the objective of an event is searched. The bridge of the Blood Castle and the
    /// castle behind it are about 90 tiles long.
    /// </summary>
    private const int ObjectiveSearchRadius = 120;

    /// <summary>
    /// How long the leader has to be on a map before the team follows. It's just enough for the client of the
    /// player to load the map, and to not get dragged through a map which the player only passes.
    /// </summary>
    private static readonly TimeSpan TeamSettleTime = TimeSpan.FromSeconds(3);

    private GameMap? _teamMap;
    private DateTimeOffset _teamMapSinceUtc;

    /// <summary>
    /// Keeps a member of the team of a player around its leader. In contrast to a bot which was just invited
    /// into a party, it follows everywhere at once, without paying for it, no matter if the map is too strong
    /// for it, and it does no errands besides the shopping in town (see <see cref="TryShopWithTeamAsync"/>).
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="inSafezone">Whether the bot stands in the safezone.</param>
    /// <param name="isStuck">Whether the bot didn't move for a while.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot belongs to a team, so that its own routine has to wait.</returns>
    internal async ValueTask<bool> TryFollowTeamLeaderAsync(GameMap map, bool inSafezone, bool isStuck, CancellationToken cancellationToken)
    {
        if (!this._player.IsTeamMember)
        {
            this._teamMap = null;
            return false;
        }

        if (this._player.Party is not { } party
            || !party.PartyList.Any(member => member is OfflinePartyMember || (member is Player and not OfflinePlayer)))
        {
            // The player left the party, or sent the bot away.
            this._player.IsTeamMember = false;
            return false;
        }

        if (party.PartyMaster is not Player leader || leader is OfflinePlayer)
        {
            // The player lost the connection. The bot keeps the place in the party for a while (see
            // BotPartyHandler), and follows its own routine until then.
            return false;
        }

        this.AbandonErrandsOfTeamMember();
        if (!leader.IsAlive
            || leader.CurrentMap is not { } leaderMap
            || (this._player.SiegeOrder is null && !BotGatheringHandler.IsPlaceAllowed(leader)))
        {
            // The bot waits until the leader respawned or left the event. It enters an event together with
            // the leader, see BotMiniGameHandler.
            this._teamMap = null;
            return true;
        }

        var now = this._timeProvider.GetUtcNow();
        if (!ReferenceEquals(this._teamMap, leaderMap))
        {
            this._teamMap = leaderMap;
            this._teamMapSinceUtc = now;
        }

        if (await this.TryShopWithTeamAsync(map, leader, isStuck, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        if (IsOutOfReach(map, this._player.Position, leaderMap, leader.Position))
        {
            if (now - this._teamMapSinceUtc >= TeamSettleTime)
            {
                await this.ArriveAsync(leaderMap, leader, MinimumTeamDistance, MaximumTeamDistance, leader.Position).ConfigureAwait(false);
            }

            return true;
        }

        if (this._player.IsWalking && !isStuck)
        {
            return true;
        }

        if (isStuck)
        {
            this._lastMoveUtc = DateTime.UtcNow;
        }

        await this.EvaluateFollowerHuntingAsync(map, leader, inSafezone, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Brings a member of the team out of an event when its leader left it, e.g. by dying there. Otherwise
    /// the leader would have to wait until the bots finished the event.
    /// </summary>
    /// <returns><c>true</c>, if the leader is outside, so that the bot has no business in the event anymore.</returns>
    internal async ValueTask<bool> TryLeaveEventWithTeamLeaderAsync()
    {
        if (!this._player.IsTeamMember
            || this._player.Party?.PartyMaster is not Player leader
            || leader is OfflinePlayer
            || !leader.IsAlive
            || leader.CurrentMap is not { } leaderMap
            || !BotGatheringHandler.IsPlaceAllowed(leader))
        {
            this._teamMap = null;
            return false;
        }

        var now = this._timeProvider.GetUtcNow();
        if (!ReferenceEquals(this._teamMap, leaderMap))
        {
            this._teamMap = leaderMap;
            this._teamMapSinceUtc = now;
        }

        if (now - this._teamMapSinceUtc < TeamSettleTime)
        {
            return false;
        }

        await this.ArriveAsync(leaderMap, leader, MinimumTeamDistance, MaximumTeamDistance, leader.Position).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Brings the bot to a safe place when it's in danger of falling down, like at the edge of the Chaos Castle.
    /// </summary>
    /// <param name="map">The map of the event.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot is on its way to a safe place; otherwise, <c>false</c>.</returns>
    internal async ValueTask<bool> TryRetreatFromFallingGroundAsync(GameMap map, CancellationToken cancellationToken)
        => this._player.CurrentMiniGame?.GetRefuge(this._player.Position) is { } refuge
           && await this.TravelTowardAsync(map, refuge, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Keeps a member of the team at the side of its leader in an event: it fights what is around the leader,
    /// and moves on as soon as the leader does, even when there are still opponents around the bot itself.
    /// </summary>
    /// <param name="map">The map of the event.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns>
    /// <c>true</c>, if the bot follows its leader; <c>false</c>, if it takes part in the event on its own.
    /// </returns>
    internal async ValueTask<bool> TryAdvanceWithTeamLeaderAsync(GameMap map, CancellationToken cancellationToken)
    {
        if (!this._player.IsTeamMember
            || this.GetPartyLeaderToFollow() is not { } leader
            || leader is OfflinePlayer
            || !ReferenceEquals(leader.CurrentMap, map))
        {
            return false;
        }

        if (this._player.CurrentMiniGame is { IsEventRunning: true, Definition.Type: MiniGameType.ChaosCastle }
            && !map.GetAttackablesInRange(leader.Position, HuntingRange).Any(this.IsEventTarget)
            && this.TryFindNearestEventTargetGround(map, out var ground))
        {
            // The guards only come when they see somebody. The arena is small, so the bot looks for them on its own.
            this._player.HuntingOrigin = this._player.Position;
            if (!this._player.IsWalking && !map.GetAttackablesInRange(this._player.Position, HuntingRange).Any(this.IsEventTarget))
            {
                await this.TravelTowardAsync(map, ground, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }

        this._player.HuntingOrigin = leader.Position;
        if (this._player.IsWalking)
        {
            return true;
        }

        var isAtCloseQuarters = map.GetAttackablesInRange(leader.Position, HuntingRange).Any(this.IsEventTargetOrObstacle)
                                && map.GetAttackablesInRange(this._player.Position, CloseQuartersDistance).Any(this.IsEventTargetOrObstacle);
        var allowedDistance = isAtCloseQuarters ? HuntingRange : TeamEventDistance;

        if (this._player.GetDistanceTo(leader.Position) > allowedDistance)
        {
            var place = this.GetPlaceAroundLeader(map, leader);
            place = this._player.CurrentMiniGame?.GetRefuge(place) ?? place;
            _ = await this.TravelTowardAsync(map, place, cancellationToken).ConfigureAwait(false)
                || await this.TravelTowardAsync(map, leader.Position, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Lets a member of the team charge through the Blood Castle: it clears the bridge ahead of its leader,
    /// and heads for the gate, the guards behind it and the statue as soon as the way there is free. It
    /// waits when the leader falls back, and catches up when the leader is the one who runs ahead.
    /// </summary>
    /// <param name="map">The map of the event.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns>
    /// <c>true</c>, if the bot charges; <c>false</c>, if there is nothing to charge at, e.g. because the event
    /// didn't start yet, or because the statue fell and the weapon has to be brought back.
    /// </returns>
    internal async ValueTask<bool> TryChargeWithTeamLeaderAsync(GameMap map, CancellationToken cancellationToken)
    {
        if (!this._player.IsTeamMember
            || this._player.CurrentMiniGame is not { IsEventRunning: true, Definition.Type: MiniGameType.BloodCastle } game
            || this.GetPartyLeaderToFollow() is not { } leader
            || leader is OfflinePlayer
            || !ReferenceEquals(leader.CurrentMap, map)
            || GetEventObjective(game, map, leader.Position) is not { } objective)
        {
            return false;
        }

        var position = this._player.Position;
        this._player.HuntingOrigin = position;
        if (this._player.IsWalking)
        {
            return true;
        }

        var distanceToLeader = this._player.GetDistanceTo(leader.Position);
        var distanceToObjective = position.EuclideanDistanceTo(objective);
        var isBehindLeader = distanceToObjective > leader.Position.EuclideanDistanceTo(objective) + TeamEventDistance;
        if (isBehindLeader || distanceToLeader > TeamChargeDistance + HuntingRange)
        {
            await this.TravelTowardAsync(map, leader.Position, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (distanceToObjective <= ObjectiveDistance || distanceToLeader > TeamChargeDistance)
        {
            // The bot attacks from here, or waits for its leader.
            return true;
        }

        if (await this.TravelTowardAsync(map, objective, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        // The bridge isn't down yet, so the monsters on it have to be killed first.
        if (!this._player.IsAtSafezone()
            && map.GetAttackablesInRange(position, TeamEventDistance).Any(this.IsEventTarget))
        {
            return true;
        }

        var target = map.GetAttackablesInRange(leader.Position, TeamChargeDistance)
            .Where(this.IsEventTarget)
            .OrderBy(monster => monster.GetDistanceTo(position))
            .Take(2)
            .SelectRandom();
        if (target is not null)
        {
            await this.TravelTowardAsync(map, target.Position, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Gets the place which the players have to reach next: the gate or the statue, or the closest monster
    /// which has to be killed to get to the next phase of the event.
    /// </summary>
    private static Point? GetEventObjective(MiniGameContext game, GameMap map, Point center)
    {
        var objects = map.GetAttackablesInRange(center, ObjectiveSearchRadius).Where(o => o.IsAlive).ToList();
        if (objects.OfType<Destructible>().FirstOrDefault() is { } obstacle)
        {
            return obstacle.Position;
        }

        return game.NextEventTarget is { } targetDefinition
            ? objects.OfType<Monster>()
                .Where(monster => monster.Definition.Number == targetDefinition.Number)
                .MinBy(monster => monster.GetDistanceTo(center))?.Position
            : null;
    }

    private bool IsEventTargetOrObstacle(IAttackable attackable)
        => attackable is Destructible { IsAlive: true } || this.IsEventTarget(attackable);

    private void AbandonErrandsOfTeamMember()
    {
        this._player.HuntingSpot = null;
        if (this._player.IsOnShoppingTrip || this._player.IsOnBuffTrip || this._player.IsOnChaosMachineTrip || this._player.HasRevengeIntent)
        {
            this.AbandonErrands();
        }
    }
}
