// <copyright file="IllusionTempleChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which brings the player and the bots of the party into a private Illusion Temple.
/// </summary>
/// <remarks>
/// The original event splits everybody into two teams. Here, the party stays together, and as many bots of the other camp
/// are the opponents, see <see cref="Bots.BotTempleHandler"/>.
/// </remarks>
/// <example>
/// <c>/it</c> - Illusion Temple of the own level.
/// <c>/it 3</c> - Illusion Temple 3.
/// </example>
[Guid("9C5B0A7E-3D64-4E19-8F27-61D2A4B8E35C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleChatCommandPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(PrivateEventChatCommandArgs), CharacterStatus.Normal)]
public class IllusionTempleChatCommandPlugIn : PrivateEventChatCommandPlugInBase
{
    private const string Command = "/it";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override MiniGameType EventType => MiniGameType.IllusionTemple;
}
