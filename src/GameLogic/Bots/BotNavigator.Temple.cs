// <copyright file="BotNavigator.Temple.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.GameLogic.MiniGames;

/// <content>
/// The behavior of a bot in the Illusion Temple, see <see cref="BotTempleHandler"/>.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// Lets the bot fetch the relic, bring it to the storage of its team, or go after the opponent who carries it.
    /// </summary>
    /// <param name="map">The map of the event.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot is busy with the relic; otherwise, <c>false</c>.</returns>
    internal async ValueTask<bool> TryPlayTempleAsync(GameMap map, CancellationToken cancellationToken)
    {
        if (this._player.CurrentMiniGame is not IllusionTempleContext { IsEventRunning: true } temple
            || BotTempleHandler.GetGoal(this._player, temple) is not { } goal)
        {
            this._player.ErrandInEvent = null;
            return false;
        }

        // A bot which is on its way with the relic, or to it, doesn't stop for a fight.
        this._player.ErrandInEvent = goal is Player ? null : temple;
        this._player.HuntingOrigin = this._player.Position;
        if (this._player.IsWalking)
        {
            return true;
        }

        if (goal is not Player && this._player.IsInRange(goal.Position, BotTempleHandler.RelicDistance))
        {
            var player = this._player;
            player.PendingBotActions.Enqueue(() => BotTempleHandler.HandleRelicAsync(player, temple));
            return true;
        }

        if (goal is Player && this._player.IsInRange(goal.Position, HuntingRange))
        {
            // The combat handler attacks from here, and comes closer if it has to.
            return true;
        }

        if (await this.TravelTowardAsync(map, goal.Position, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        this._player.ErrandInEvent = null;
        return false;
    }
}
