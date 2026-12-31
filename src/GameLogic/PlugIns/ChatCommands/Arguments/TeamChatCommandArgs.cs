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
    /// Gets or sets the number of bots, "status" to see the levels and stats of the party members, "swap" to get another bot
    /// instead of one of them, or "off" to dismiss the bots.
    /// </summary>
    [Argument("bots", false)]
    public string? Bots { get; set; }

    /// <summary>
    /// Gets or sets the name of the bot which should leave, for "swap".
    /// </summary>
    [Argument("name", false)]
    public string? LeavingName { get; set; }

    /// <summary>
    /// Gets or sets the class of the bot which should come instead, for "swap", see <see cref="CharacterClassNames"/>.
    /// It can also be the elf who spends nearly all of her points for energy.
    /// </summary>
    [Argument("class", false)]
    public string? ClassName { get; set; }
}
