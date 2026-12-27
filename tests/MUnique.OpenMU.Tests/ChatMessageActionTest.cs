// <copyright file="ChatMessageActionTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.PlayerActions.Chat;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests for the <see cref="ChatMessageAction"/>.
/// </summary>
[TestFixture]
internal class ChatMessageActionTest
{
    /// <summary>
    /// Tests that a command is executed instead of being told to the player whose name is still in the field for the
    /// receiver.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="isCommand">If set to <c>true</c>, the message is a command.</param>
    [TestCase("/chatactiontest now", true)]
    [TestCase("Is /chatactiontest a command?", false)]
    public async ValueTask CommandsAreNotWhisperedAsync(string message, bool isCommand)
    {
        var environment = BotGuildTestEnvironment.Create();
        var command = new Mock<IChatCommandPlugIn>();
        command.Setup(plugIn => plugIn.Key).Returns("/chatactiontest");
        command.Setup(plugIn => plugIn.MinCharacterStatusRequirement).Returns(CharacterStatus.Normal);
        environment.Context.PlugInManager.RegisterPlugInAtPlugInPoint(command.Object);
        var sender = await environment.AddHumanAsync("Sender").ConfigureAwait(false);
        var receiver = await environment.AddHumanAsync("Receiver").ConfigureAwait(false);
        environment.Context.PlayersByCharacterName.TryAdd(receiver.Name, receiver);

        await new ChatMessageAction().ChatMessageAsync(sender, receiver.Name, message, true).ConfigureAwait(false);

        command.Verify(plugIn => plugIn.HandleCommandAsync(sender, message), isCommand ? Times.Once : Times.Never);
        Mock.Get(receiver.ViewPlugIns.GetPlugIn<IChatViewPlugIn>()!).Verify(view => view.ChatMessageAsync(message, sender.Name, ChatMessageType.Whisper), isCommand ? Times.Never : Times.Once);
    }
}
