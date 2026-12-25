// <copyright file="AllyChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="AllyChatCommandPlugIn"/>.
/// </summary>
public class AllyChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the guild name. If it's empty, all guilds of the ally camp are meant.
    /// </summary>
    [Argument("guildname", false)]
    [ValueReference(ChatCommandValueReference.GuildName)]
    public string? GuildName { get; set; }
}
