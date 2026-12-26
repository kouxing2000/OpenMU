// <copyright file="CastleSiegeBattleStartResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.CastleSiege;

/// <summary>
/// The result of <see cref="CastleSiegePlugIn.StartBattleAsync"/>.
/// </summary>
internal enum CastleSiegeBattleStartResult
{
    /// <summary>
    /// The preparation of the battle begins.
    /// </summary>
    Success,

    /// <summary>
    /// The game server has no castle siege, or it's not ready yet.
    /// </summary>
    NotAvailable,

    /// <summary>
    /// There already is a battle, or the one of the weekly schedule is about to begin and has attackers.
    /// </summary>
    BattleIsOngoing,

    /// <summary>
    /// One of the guilds doesn't exist, or both are in the same alliance.
    /// </summary>
    NoOpponents,
}
