// <copyright file="BotTeamStatus.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The outcome of the attempt to form a team of bots, see <see cref="BotTeamHandler.FormAsync"/>.
/// </summary>
internal enum BotTeamStatus
{
    /// <summary>
    /// The bots of the party follow the player.
    /// </summary>
    Success,

    /// <summary>
    /// The player is dead, or already in an event.
    /// </summary>
    PlayerIsBusy,

    /// <summary>
    /// The player is in the party of somebody else.
    /// </summary>
    PlayerIsNotPartyMaster,

    /// <summary>
    /// The party of the player is full, and there is no bot in it.
    /// </summary>
    PartyIsFull,

    /// <summary>
    /// All bots are busy.
    /// </summary>
    NobodyIsFree,

    /// <summary>
    /// There is no bot with this name in the team, see <see cref="BotTeamHandler.SwapAsync"/>.
    /// </summary>
    NotInTeam,
}
