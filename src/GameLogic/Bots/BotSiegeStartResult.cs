// <copyright file="BotSiegeStartResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The result of the attempt to start a castle siege with bots, see <see cref="BotSiegeHandler.StartAsync"/>.
/// </summary>
internal enum BotSiegeStartResult
{
    /// <summary>
    /// The preparation begins.
    /// </summary>
    Success,

    /// <summary>
    /// The game server has no castle siege.
    /// </summary>
    NotAvailable,

    /// <summary>
    /// There already is a siege.
    /// </summary>
    BattleIsOngoing,

    /// <summary>
    /// The player isn't the master of a guild.
    /// </summary>
    NotGuildMaster,

    /// <summary>
    /// The player is in a guild war, a duel or an event, or can't leave the place for another reason.
    /// </summary>
    PlayerIsBusy,

    /// <summary>
    /// There is no alliance of bots which could be the opponent.
    /// </summary>
    NoOpponents,
}
