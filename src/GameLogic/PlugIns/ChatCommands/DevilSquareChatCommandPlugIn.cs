// <copyright file="DevilSquareChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which brings the player and the bots of the party into a private Devil Square.
/// </summary>
/// <example>
/// <c>/ds</c> - Devil Square of the own level.
/// <c>/ds 3</c> - Devil Square 3.
/// </example>
[Guid("D3A7E94B-6F15-4C88-A1B2-5E8C7D60F219")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DevilSquareChatCommandPlugIn_Name), Description = nameof(PlugInResources.DevilSquareChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(PrivateEventChatCommandArgs), CharacterStatus.Normal)]
public class DevilSquareChatCommandPlugIn : PrivateEventChatCommandPlugInBase
{
    private const string Command = "/ds";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override MiniGameType EventType => MiniGameType.DevilSquare;
}
