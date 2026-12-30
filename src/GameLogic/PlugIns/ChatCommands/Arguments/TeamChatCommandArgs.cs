// <copyright file="TeamChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="TeamChatCommandPlugIn"/>.
/// </summary>
public class TeamChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the number of bots, "status" to see the levels and stats of the party members, or "off" to dismiss the bots.
    /// </summary>
    [Argument("bots", false)]
    public string? Bots { get; set; }
}
