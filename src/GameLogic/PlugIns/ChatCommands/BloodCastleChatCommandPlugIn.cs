// <copyright file="BloodCastleChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which brings the player and the bots of the party into a private Blood Castle.
/// </summary>
/// <example>
/// <c>/bc</c> - Blood Castle of the own level.
/// <c>/bc 3</c> - Blood Castle 3.
/// </example>
[Guid("8C2B5F1E-47A6-4D0B-9E63-1B7D0F3A92C4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BloodCastleChatCommandPlugIn_Name), Description = nameof(PlugInResources.BloodCastleChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(PrivateEventChatCommandArgs), CharacterStatus.Normal)]
public class BloodCastleChatCommandPlugIn : PrivateEventChatCommandPlugInBase
{
    private const string Command = "/bc";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override MiniGameType EventType => MiniGameType.BloodCastle;
}
