// <copyright file="BotNavigator.War.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The behavior of a bot in the battle of a guild war.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// The bots don't set out for a battle at the same moment, but within this number of seconds.
    /// </summary>
    private const int MusterSeconds = 10;

    /// <summary>
    /// The least distance to the human guild master at which the bots wait for opponents.
    /// </summary>
    private const int MinimumWaitingDistance = 6;

    /// <summary>
    /// The usual highest distance to the human guild master at which the bots wait for opponents.
    /// </summary>
    private const int MaximumWaitingDistance = 18;

    /// <summary>
    /// How long a bot waits at the same place. The player moves on meanwhile.
    /// </summary>
    private static readonly TimeSpan WaitingPlaceDuration = TimeSpan.FromSeconds(20);

    private BotBattle? _battle;
    private DateTimeOffset _musterUtc;
    private Point? _waitingPlace;
    private DateTimeOffset _waitingPlaceSinceUtc;

    /// <summary>
    /// Lets the bot fight in the battle of a guild war: it goes to the map of the human guild master,
    /// marches at the closest opponent, and leaves the fight itself to the combat handler. As long as
    /// all opponents are in a safezone, it waits outside of it.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="inSafezone">Indicates whether the bot currently is in the safezone of the map.</param>
    /// <param name="isStuck">Indicates whether the bot didn't move for a while.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the battle consumed this tick.</returns>
    internal async ValueTask<bool> TryFightBattleAsync(GameMap map, bool inSafezone, bool isStuck, CancellationToken cancellationToken)
    {
        if (this._player.Battle is not { } battle)
        {
            this._battle = null;
            return false;
        }

        if (battle.IsActive && battle.IsAbandoned(DateTime.UtcNow))
        {
            this._player.Logger.LogInformation("Bot '{Name}' cancels the guild war, because the bot guilds were switched off.", this._player.Name);
            battle.Score.Cancel();
        }

        if (!battle.IsActive)
        {
            this._player.Battle = null;
            return false;
        }

        if (!ReferenceEquals(this._battle, battle))
        {
            this.PrepareForBattle(battle);
        }

        if (BotPartyHandler.HasHumanCompanion(this._player)
            || this._player.MarketShift is not null
            || this._player.EventMeeting is not null)
        {
            return false;
        }

        if (this._player.IsWalking && !isStuck)
        {
            return true;
        }

        if (battle.RallyPlayer.CurrentMap is not { } battleMap)
        {
            // The player is changing the map right now.
            return true;
        }

        if (!ReferenceEquals(battleMap, map))
        {
            // A bot which can't get there keeps hunting, until another one takes its place in the war.
            return this._timeProvider.GetUtcNow() >= this._musterUtc
                   && BotGuildWarHandler.CanReach(this._player, battle.RallyPlayer)
                   && await this.TryHandleCrossMapLeaderFollowAsync(map, battle.RallyPlayer, cancellationToken).ConfigureAwait(false);
        }

        if (battle.FindNearestOpponent(this._player, map) is { } opponent)
        {
            await this.MarchAtOpponentAsync(map, battle, opponent, inSafezone, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this.WaitForOpponentsAsync(map, battle, inSafezone, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private void PrepareForBattle(BotBattle battle)
    {
        this._battle = battle;
        this._musterUtc = this._timeProvider.GetUtcNow().AddMilliseconds(Rand.NextInt(0, MusterSeconds * 1000));
        this._waitingPlace = null;
        this._player.HuntingSpot = null;
        this.AbandonErrands();
        if (battle.RallyPlayer.CurrentMap is { } battleMap)
        {
            // The player is already there, so there is nothing to wait for.
            this._leaderMapId = battleMap.Id;
            this._leaderOnMapSinceUtc = DateTimeOffset.MinValue;
        }
    }

    /// <summary>
    /// Forgets the errands which are under way, because their targets mean nothing on another map.
    /// </summary>
    private void AbandonErrands()
    {
        this._shoppingTarget = null;
        this._player.IsOnShoppingTrip = false;
        this._buffTarget = null;
        this._player.IsOnBuffTrip = false;
        this._chaosMachineTarget = null;
        this._player.IsOnChaosMachineTrip = false;
        this._errandHomeWarpUtc = DateTimeOffset.MinValue;
        this._travelPath = null;
        this._hasDestination = false;
        if (this._player.HasRevengeIntent)
        {
            this._player.ExpireRevenge("the bot is needed elsewhere");
        }
    }

    private async ValueTask MarchAtOpponentAsync(GameMap map, BotBattle battle, Player opponent, bool inSafezone, CancellationToken cancellationToken)
    {
        this._waitingPlace = null;
        var isFighting = DateTime.UtcNow - this._player.LastAttackUtc < StuckTimeout;
        if (isFighting)
        {
            this._lastMoveUtc = DateTime.UtcNow;
        }

        // Close enough: the combat handler approaches and strikes. When it doesn't get there for a
        // while, e.g. because of a wall between both, the bot walks around it.
        var isStuck = DateTime.UtcNow - this._lastMoveUtc > StuckTimeout;
        if (!inSafezone && !isStuck && this._player.GetDistanceTo(opponent.Position) <= TravelStopRange)
        {
            return;
        }

        if (isStuck)
        {
            this._lastMoveUtc = DateTime.UtcNow;
        }

        this._destination = opponent.Position;
        this._hasDestination = true;
        if (!await this.TravelTowardAsync(map, opponent.Position, cancellationToken).ConfigureAwait(false))
        {
            // No way to the opponent, e.g. on another floor of the map - then to where the battle is.
            await this.TryRegroupWithLeaderOnSameMapAsync(map, battle.RallyPlayer, cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask WaitForOpponentsAsync(GameMap map, BotBattle battle, bool inSafezone, CancellationToken cancellationToken)
    {
        // Waiting is not "stuck".
        this._lastMoveUtc = DateTime.UtcNow;
        var now = this._timeProvider.GetUtcNow();
        if (this._waitingPlace is null || now - this._waitingPlaceSinceUtc > WaitingPlaceDuration)
        {
            this._waitingPlace = BotStandingPlace.TryFind(map, battle.RallyPlayer.Position, MinimumWaitingDistance, MaximumWaitingDistance, mayBeInSafezone: false);
            this._waitingPlaceSinceUtc = now;
        }

        // Close enough: meanwhile, the bot may hunt the monsters around the place.
        if (this._waitingPlace is not { } place || (!inSafezone && this._player.GetDistanceTo(place) <= TravelStopRange))
        {
            this._hasDestination = false;
            return;
        }

        this._destination = place;
        this._hasDestination = true;
        if (!await this.TravelTowardAsync(map, place, cancellationToken).ConfigureAwait(false))
        {
            this._waitingPlace = null;
            await this.TryRegroupWithLeaderOnSameMapAsync(map, battle.RallyPlayer, cancellationToken).ConfigureAwait(false);
        }
    }
}
