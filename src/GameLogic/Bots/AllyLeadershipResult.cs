// <copyright file="AllyLeadershipResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The result of the attempt to become the master of the guild which leads the ally camp, see <see cref="AllyLeadership"/>.
/// </summary>
internal enum AllyLeadershipResult
{
    /// <summary>
    /// The player is the master of the guild now.
    /// </summary>
    Success,

    /// <summary>
    /// The player already was the master of the guild.
    /// </summary>
    IsLeaderAlready,

    /// <summary>
    /// The player is the master of another guild, which would be disbanded without a master.
    /// </summary>
    IsMasterOfOtherGuild,

    /// <summary>
    /// The player or the guild is in a guild war at the moment.
    /// </summary>
    IsAtWar,

    /// <summary>
    /// The name of the guild isn't configured, or it can't be used.
    /// </summary>
    NotAvailable,

    /// <summary>
    /// A rule of the game doesn't allow it. The player was already told which one.
    /// </summary>
    Denied,

    /// <summary>
    /// The guild server couldn't save the change.
    /// </summary>
    Failed,
}
