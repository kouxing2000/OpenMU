// <copyright file="BotSoccerStartResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The result of the attempt to start a soccer match, see <see cref="BotSoccerHandler.StartAsync"/>.
/// </summary>
internal enum BotSoccerStartResult
{
    /// <summary>
    /// The match begins.
    /// </summary>
    Success,

    /// <summary>
    /// The game server has no soccer field.
    /// </summary>
    NoField,

    /// <summary>
    /// There already is a match on the field.
    /// </summary>
    FieldIsTaken,

    /// <summary>
    /// The player is in a guild war, a duel or an event, or can't leave the place for another reason.
    /// </summary>
    PlayerIsBusy,

    /// <summary>
    /// There are no free bots which could play as opponents.
    /// </summary>
    NoOpponents,
}
