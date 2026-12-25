// <copyright file="BotRecruitmentResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The result of the attempt to take a bot into the guild of a player, see <see cref="BotGuildRecruiter"/>.
/// </summary>
internal enum BotRecruitmentResult
{
    /// <summary>
    /// The bot is a member of the player's guild now.
    /// </summary>
    Success,

    /// <summary>
    /// There is no such bot, or no suitable one is left.
    /// </summary>
    NotFound,

    /// <summary>
    /// The bot belongs to the enemy camp.
    /// </summary>
    IsEnemy,

    /// <summary>
    /// The bot is the master of its guild.
    /// </summary>
    IsGuildMaster,

    /// <summary>
    /// The bot already is a member of the player's guild.
    /// </summary>
    IsMember,

    /// <summary>
    /// The bot fights in a guild war at the moment.
    /// </summary>
    IsAtWar,

    /// <summary>
    /// The ally camp already follows the guild of another player.
    /// </summary>
    CampIsTaken,

    /// <summary>
    /// A rule of the game doesn't allow it. The player was already told which one.
    /// </summary>
    Denied,
}
