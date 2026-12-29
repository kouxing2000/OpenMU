// <copyright file="ChaosCastleChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which brings the player and the bots of the party into a private Chaos Castle.
/// </summary>
/// <remarks>
/// The original event splits the party up, so that everybody fights everybody. Here, the team stays together: its
/// members can't hurt each other, and win when nobody else is left.
/// </remarks>
/// <example>
/// <c>/cc</c> - Chaos Castle of the own level.
/// <c>/cc 3</c> - Chaos Castle 3.
/// </example>
[Guid("C71FCEA4-44A7-4493-86B0-4CFA65898B2B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosCastleChatCommandPlugIn_Name), Description = nameof(PlugInResources.ChaosCastleChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(PrivateEventChatCommandArgs), CharacterStatus.Normal)]
public class ChaosCastleChatCommandPlugIn : PrivateEventChatCommandPlugInBase
{
    private const string Command = "/cc";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override MiniGameType EventType => MiniGameType.ChaosCastle;
}
