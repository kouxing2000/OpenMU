// <copyright file="ICastleSiegeBattleStatePlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Views.CastleSiege;

/// <summary>
/// A view which informs a player about the start and the end of the Castle Siege battle.
/// </summary>
public interface ICastleSiegeBattleStatePlugIn : IViewPlugIn
{
    /// <summary>
    /// Shows whether the battle is going on. Only then, the game client lets the player attack the members
    /// of the other sides like any other enemy.
    /// </summary>
    /// <param name="isOngoing">Whether the battle is going on.</param>
    /// <param name="remainingTime">The remaining time of the battle.</param>
    /// <returns>A task that represents the asynchronous show operation.</returns>
    ValueTask ShowBattleStateAsync(bool isOngoing, TimeSpan remainingTime);
}
