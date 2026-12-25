// <copyright file="PvpChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="PvpChatCommandPlugIn"/>.
/// </summary>
public class PvpChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the new state, "on" or "off". If it's empty, the current state is shown.
    /// </summary>
    [Argument("state", false)]
    [ValidValues("on", "off")]
    public string? State { get; set; }
}
