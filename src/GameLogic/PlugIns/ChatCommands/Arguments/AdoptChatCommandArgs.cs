// <copyright file="AdoptChatCommandArgs.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

using MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// Arguments used by <see cref="AdoptChatCommandPlugIn"/>.
/// </summary>
public class AdoptChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the name of the bot, or "off" to make the teammate an ordinary bot again.
    /// </summary>
    [Argument("bot", false)]
    public string? BotName { get; set; }

    /// <summary>
    /// Gets or sets the name of the old friend who the bot should be, see <see cref="ITeammateBrain.GetFriendAsync"/>.
    /// </summary>
    [Argument("friend", false)]
    public string? OldFriendName { get; set; }
}
