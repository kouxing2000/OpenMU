// <copyright file="CastleSiegeBattleNotifier.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.CastleSiege;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.Views.CastleSiege;

/// <summary>
/// Tells the game clients whether the Castle Siege battle is going on.
/// </summary>
internal static class CastleSiegeBattleNotifier
{
    /// <summary>
    /// Sends the current state of the battle to a player.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current time.</param>
    internal static ValueTask SynchronizePlayerAsync(CastleSiegeContext context, Player player, DateTime utcNow)
    {
        var isOngoing = context.CurrentState == CastleSiegeState.Start;
        var remainingTime = context.GetRemainingTime(utcNow);
        return player.InvokeViewPlugInAsync<ICastleSiegeBattleStatePlugIn>(p => p.ShowBattleStateAsync(isOngoing, remainingTime));
    }

    /// <summary>
    /// Sends the current state of the battle to all players on the Castle Siege map. Those who left the map during
    /// the battle have to know about its end, too.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <param name="utcNow">The current time.</param>
    internal static async ValueTask BroadcastAsync(CastleSiegeContext context, DateTime utcNow)
    {
        IEnumerable<Player> players = context.CurrentState == CastleSiegeState.Start
            ? context.GetSiegePlayers()
            : await context.GameContext.GetPlayersAsync().ConfigureAwait(false);
        foreach (var player in players.Where(player => player.PlayerState.CurrentState == PlayerState.EnteredWorld))
        {
            await SynchronizePlayerAsync(context, player, utcNow).ConfigureAwait(false);
        }
    }
}
