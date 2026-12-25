// <copyright file="SoccerChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="SoccerChatCommandPlugIn"/>.
/// </summary>
public class SoccerChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the number of players per team, or "off" to end the match.
    /// </summary>
    [Argument("players", false)]
    public string? Players { get; set; }
}
