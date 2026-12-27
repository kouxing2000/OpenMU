// <copyright file="MoveChatCommandPlugInTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests for the <see cref="MoveChatCommandPlugIn"/>.
/// </summary>
[TestFixture]
internal class MoveChatCommandPlugInTest
{
    /// <summary>
    /// Tests that a player is told when there is no map with the entered name.
    /// </summary>
    [Test]
    public async ValueTask UnknownMapIsReportedAsync()
    {
        var environment = BotGuildTestEnvironment.Create(null);
        var player = await environment.AddHumanAsync("Player").ConfigureAwait(false);

        await new MoveChatCommandPlugIn().HandleCommandAsync(player, "/move Nowhere7").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(view => view.ShowMessageAsync(It.Is<string>(text => text.Contains("Nowhere7")), It.IsAny<MessageType>()), Times.Once);
    }
}
