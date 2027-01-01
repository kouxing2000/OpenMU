// <copyright file="GuildWarWithBotsChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="GuildWarChatCommandPlugIn"/>.
/// </summary>
public class GuildWarWithBotsChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the guild name. Without one, the opponents are the bot guilds of the enemy camp.
    /// </summary>
    [Argument("guildname", false)]
    [ValueReference(ChatCommandValueReference.GuildName)]
    public string? GuildName { get; set; }
}
