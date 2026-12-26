// <copyright file="SiegeChatCommandTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Properties;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests for the chat command which starts, shows and stops a castle siege.
/// </summary>
[TestFixture]
internal class SiegeChatCommandTest
{
    /// <summary>
    /// Tests which side the player gets by the command.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="playerAttacks">Whether the player should attack.</param>
    [TestCase("/siege", true)]
    [TestCase("/siege attack", true)]
    [TestCase("/siege defend", false)]
    public async ValueTask CommandStartsTheSiegeAsync(string command, bool playerAttacks)
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);

        await ExecuteAsync(environment.Host, command).ConfigureAwait(false);

        Assert.That(environment.Handler.Siege, Is.Not.Null);
        Assert.That(environment.Siege.GetFinalGuild(environment.Host.GuildStatus!.GuildId)?.Side, playerAttacks ? Is.EqualTo(CastleSiegeJoinSide.Attack1) : Is.EqualTo(CastleSiegeJoinSide.Defense));
    }

    /// <summary>
    /// Tests that a player who isn't a guild master becomes the leader of the ally camp, and starts the siege with
    /// the same command. It doesn't happen when the siege can't start anyway.
    /// </summary>
    [Test]
    public async ValueTask PlayerWithoutGuildBecomesLeaderAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20, false).ConfigureAwait(false);
        var player = environment.Host;
        Assert.That(player.GuildStatus, Is.Null);

        player.IsAlive = false;
        await ExecuteAsync(player, "/siege").ConfigureAwait(false);
        Assert.That(player.GuildStatus, Is.Null);
        VerifyMessage(player, player.GetLocalizedMessage(nameof(PlayerMessage.SiegePlayerIsBusy)));

        player.IsAlive = true;
        await ExecuteAsync(player, "/siege").ConfigureAwait(false);
        Assert.That(player.GuildStatus?.Position, Is.EqualTo(GuildPosition.GuildMaster));
        Assert.That(environment.Handler.Siege, Is.Not.Null);
        Assert.That(environment.Battle.Orders.Select(order => order.IsAttacker).Distinct().Count(), Is.EqualTo(2), "Bots fight on both sides.");
    }

    /// <summary>
    /// Tests that only the player who started the siege, and a game master, can stop it.
    /// </summary>
    [Test]
    public async ValueTask OnlyStarterAndGameMasterStopTheSiegeAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var other = await environment.Guilds.AddHumanAsync("Other").ConfigureAwait(false);
        await ExecuteAsync(environment.Host, "/siege").ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);

        await ExecuteAsync(other, "/siege stop").ConfigureAwait(false);
        Assert.That(environment.Handler.Siege, Is.Not.Null);
        VerifyMessage(other, "Hero");
        other.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await ExecuteAsync(other, "/siege stop").ConfigureAwait(false);
        Assert.That(environment.Handler.Siege, Is.Null);

        await ExecuteAsync(environment.Host, "/siege").ConfigureAwait(false);
        Assert.That(environment.Handler.Siege, Is.Not.Null);
        await ExecuteAsync(environment.Host, "/siege off").ConfigureAwait(false);
        Assert.That(environment.Handler.Siege, Is.Null);
    }

    /// <summary>
    /// Tests that the status contains the health of the gates of each line.
    /// </summary>
    [Test]
    public async ValueTask StatusShowsTheGatesAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        await environment.DestroyGateAsync(environment.Battle.Field.GateLines[0][0]).ConfigureAwait(false);
        var gate = environment.Battle.GetStandingGates()[environment.Battle.Field.GateLines[1][0]];
        gate.Health = gate.MaximumHealth / 4;

        await ExecuteAsync(environment.Host, "/siege status").ConfigureAwait(false);

        VerifyMessage(environment.Host, environment.Host.GetLocalizedMessage(nameof(PlayerMessage.SiegeStatusLineBroken)));
        VerifyMessage(environment.Host, "25%, 100%");
    }

    /// <summary>
    /// Tests the messages when the command can't do anything.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="message">The key of the expected message.</param>
    [TestCase("/siege", nameof(PlayerMessage.SiegeNotGuildMaster))]
    [TestCase("/siege status", nameof(PlayerMessage.SiegeNone))]
    [TestCase("/siege stop", nameof(PlayerMessage.SiegeNone))]
    [TestCase("/siege nonsense", nameof(PlayerMessage.SiegeUsage))]
    public async ValueTask MessageIsShownWithoutSiegeAsync(string command, string message)
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        environment.Guilds.Context.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>()!.Configuration!.PlayerGuildName = string.Empty;
        var player = await environment.Guilds.AddHumanAsync("Other").ConfigureAwait(false);

        await ExecuteAsync(player, command).ConfigureAwait(false);

        VerifyMessage(player, player.GetLocalizedMessage(message));
        Assert.That(environment.Handler.Siege, Is.Null);
    }

    private static ValueTask ExecuteAsync(Player player, string command) => new SiegeChatCommandPlugIn().HandleCommandAsync(player, command);

    private static void VerifyMessage(Player player, string message)
        => Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(view => view.ShowMessageAsync(It.Is<string>(text => text.Contains(message)), It.IsAny<MessageType>()), Times.AtLeastOnce);
}
