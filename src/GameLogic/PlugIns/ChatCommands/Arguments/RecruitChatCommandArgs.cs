// <copyright file="RecruitChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="RecruitChatCommandPlugIn"/>.
/// </summary>
public class RecruitChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the name of the bot. If it's empty, the most suitable one is meant.
    /// </summary>
    [Argument("name", false)]
    public string? BotName { get; set; }
}
