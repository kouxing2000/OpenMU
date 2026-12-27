// <copyright file="BotNavigator.Siege.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.PlayerActions;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The way of a bot in a castle siege.
/// </content>
internal sealed partial class BotNavigator
{
    private static readonly WarpGateAction SiegeGateAction = new();

    private BotSiege? _siege;

    /// <summary>
    /// Lets the bot take part in a castle siege: it goes to the place of its task, and leaves the fight itself
    /// to the combat handler. A bot in the team of a player follows its leader instead.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="isStuck">Whether the bot didn't move for a while.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot takes part in a siege, so that its own routine has to wait.</returns>
    internal async ValueTask<bool> TryFightSiegeAsync(GameMap map, bool isStuck, CancellationToken cancellationToken)
    {
        if (this._player.SiegeOrder is not { IsEscort: false } order)
        {
            this._siege = null;
            return false;
        }

        var siege = order.Siege;
        if (!ReferenceEquals(this._siege, siege))
        {
            this._siege = siege;
            this._player.HuntingSpot = null;
            this.AbandonErrands();
        }

        if (order.Task is not { } task || !ReferenceEquals(map, siege.Map))
        {
            // It waits for the start, or to be brought to the castle or back.
            this._lastMoveUtc = DateTime.UtcNow;
            return true;
        }

        if (this._player.IsWalking && !isStuck)
        {
            return true;
        }

        if (isStuck)
        {
            this._lastMoveUtc = DateTime.UtcNow;
            this._travelPath = null;
        }
        else if (task.Entrance is null && this.IsFightingInSiege(order, task))
        {
            return true;
        }
        else
        {
            // Nobody is around, or the bot is on its way into the hall. The siege is decided there, so it just strikes
            // those whom it passes. Otherwise, a few attackers in the yard would keep all defenders away from the crown.
        }

        var position = this._player.Position;
        if (task.Entrance is { } entrance && IsOnGate(entrance, position))
        {
            await SiegeGateAction.EnterGateAsync(this._player, entrance).ConfigureAwait(false);
            return true;
        }

        if (IsAtPlaceOfTask(order, task, position))
        {
            // Holding a place is not "stuck".
            this._lastMoveUtc = DateTime.UtcNow;
            return true;
        }

        this._destination = task.Place;
        this._hasDestination = true;
        await this.TravelTowardAsync(map, task.Place, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static bool IsOnGate(EnterGate gate, Point position)
        => position.X >= gate.X1 && position.X <= gate.X2 && position.Y >= gate.Y1 && position.Y <= gate.Y2;

    private static bool IsAtPlaceOfTask(BotSiegeOrder order, BotSiegeTask task, Point position)
    {
        if (task.Structure is { IsAlive: true } structure
            && order.Siege.Field.IsOutside(position, structure.Position)
            && structure.IsInRange(position, order.StructureRange))
        {
            return true;
        }

        return BotSiegeField.GetDistance(position, task.Place) <= (task.HoldsPlace || task.Entrance is not null || task.Structure is not null ? 0 : 1);
    }

    /// <summary>
    /// Determines whether there is an opponent whom the combat handler takes care of. It doesn't count when
    /// the bot can't get to it, so that both don't stare at each other over an obstacle.
    /// </summary>
    private bool IsFightingInSiege(BotSiegeOrder order, BotSiegeTask task)
    {
        var range = task.HoldsPlace ? order.AttackRange : TravelStopRange;
        if (order.Siege.FindOpponent(this._player, range, order.AttackRange) is null)
        {
            return false;
        }

        if (DateTime.UtcNow - this._player.LastAttackUtc < StuckTimeout)
        {
            this._lastMoveUtc = DateTime.UtcNow;
        }

        // Whoever holds a place has to be there first.
        return !task.HoldsPlace || BotSiegeField.GetDistance(this._player.Position, task.Place) == 0;
    }
}
