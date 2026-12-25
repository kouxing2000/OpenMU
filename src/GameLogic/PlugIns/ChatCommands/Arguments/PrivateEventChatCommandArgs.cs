// <copyright file="PrivateEventChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="PrivateEventChatCommandPlugInBase"/>.
/// </summary>
public class PrivateEventChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the event level, e.g. 3 for Devil Square 3. 0 or none takes the level which matches the character.
    /// </summary>
    [Argument("level", false)]
    public byte Level { get; set; }
}
