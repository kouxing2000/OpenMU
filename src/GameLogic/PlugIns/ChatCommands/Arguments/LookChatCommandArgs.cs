// <copyright file="LookChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="LookChatCommandPlugIn"/>.
/// </summary>
public class LookChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the name of the character whose equipment should be shown. Without it, it's the nearest one.
    /// </summary>
    [Argument("character", false)]
    public string? CharacterName { get; set; }
}
