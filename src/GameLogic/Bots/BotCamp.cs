// <copyright file="BotCamp.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The two camps of the bot guilds. Every bot belongs to exactly one of them, see <see cref="BotCamps"/>.
/// </summary>
internal enum BotCamp
{
    /// <summary>
    /// The camp which fights on the side of the players. Its guilds join the alliance of a player's guild.
    /// </summary>
    Ally,

    /// <summary>
    /// The camp which fights against the players. Its guilds form an alliance of their own.
    /// </summary>
    Enemy,
}
