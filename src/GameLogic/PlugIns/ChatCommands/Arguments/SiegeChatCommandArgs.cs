// <copyright file="SiegeChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="SiegeChatCommandPlugIn"/>.
/// </summary>
public class SiegeChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets what to do: nothing to attack the castle, "defend" to defend it, "status" or "stop".
    /// </summary>
    [Argument("defend|status|stop", false)]
    public string? Action { get; set; }
}
