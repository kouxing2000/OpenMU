// <copyright file="PrivateEventChatCommandPlugInBase.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using MUnique.OpenMU.GameLogic.PlayerActions.MiniGames;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Base class for the chat commands which bring a player into a private run of an event at any time,
/// without a ticket. The bots of the party come along. See <see cref="StartMiniGameTestRunAction"/>.
/// </summary>
public abstract class PrivateEventChatCommandPlugInBase : ChatCommandPlugInBase<PrivateEventChatCommandArgs>
{
    private readonly StartMiniGameTestRunAction _action = new();

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <summary>
    /// Gets the type of the event.
    /// </summary>
    protected abstract MiniGameType EventType { get; }

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, PrivateEventChatCommandArgs arguments)
        => await this._action.TryStartForPlayerAsync(player, this.EventType, arguments.Level > 0 ? arguments.Level : null, this.Key).ConfigureAwait(false);
}
