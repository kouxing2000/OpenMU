// <copyright file="GatherChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="GatherChatCommandPlugIn"/>.
/// </summary>
public class GatherChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the action: nothing to call the bots, or "off" to release them.
    /// </summary>
    [Argument("action", false)]
    [ValidValues("off", "on")]
    public string? Action { get; set; }
}
