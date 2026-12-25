// <copyright file="AllyLeadershipTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests for the chat command with which every player can become the leader of the ally camp.
/// </summary>
[TestFixture]
internal class AllyLeadershipTest
{
    private const string GuildName = BotGuildConfiguration.DefaultPlayerGuildName;

    /// <summary>
    /// Tests that the guild is founded when it doesn't exist yet, and that the whole ally camp follows
    /// right away, but not the enemy camp.
    /// </summary>
    [Test]
    public async ValueTask FirstLeaderFoundsTheGuildAsync()
    {
        var environment = await CreateAsync().ConfigureAwait(false);
        var player = await environment.AddHumanAsync("First", 1).ConfigureAwait(false);

        await LeadAsync(player).ConfigureAwait(false);

        var alliance = await environment.GetAllianceAsync(player.GuildStatus!.GuildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.GuildStatus.Position, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(alliance, Is.EquivalentTo(environment.Camps.GetGuilds(BotCamp.Ally).Select(guild => guild.Id).Append(player.GuildStatus.GuildId)));
            Assert.That(environment.Camps.AllyLeaderGuildId, Is.EqualTo(player.GuildStatus.GuildId));
            Assert.That(environment.Camps.GetCamp(player), Is.EqualTo(BotCamp.Ally));
        });
        Assert.That((await environment.GuildServer.GetGuildAsync(player.GuildStatus.GuildId).ConfigureAwait(false))?.Name, Is.EqualTo(GuildName));
    }

    /// <summary>
    /// Tests that another character takes over the guild with its alliance, and that the previous leader
    /// remains as a normal member, whether it's in the game or not.
    /// </summary>
    /// <param name="isOldLeaderInGame">Whether the previous leader is in the game.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask OtherCharacterTakesOverAsync(bool isOldLeaderInGame)
    {
        var environment = await CreateAsync().ConfigureAwait(false);
        var first = await environment.AddHumanAsync("First").ConfigureAwait(false);
        await LeadAsync(first).ConfigureAwait(false);
        var guildId = first.GuildStatus!.GuildId;
        var alliance = await environment.GetAllianceAsync(guildId).ConfigureAwait(false);
        if (!isOldLeaderInGame)
        {
            await environment.GuildServer.GuildMemberLeftGameAsync(guildId, first.SelectedCharacter!.Id, environment.Context.Id).ConfigureAwait(false);
            await environment.Context.RemovePlayerAsync(first).ConfigureAwait(false);
        }

        var second = await environment.AddHumanAsync("Second", 1).ConfigureAwait(false);
        await LeadAsync(second).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        var members = await environment.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        var newAlliance = await environment.GetAllianceAsync(guildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(second.GuildStatus?.GuildId, Is.EqualTo(guildId));
            Assert.That(second.GuildStatus?.Position, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(members.Where(member => member.PlayerPosition == GuildPosition.GuildMaster).Select(member => member.PlayerName), Is.EqualTo(new[] { second.Name }));
            Assert.That(members.Select(member => member.PlayerName), Is.EquivalentTo(new[] { first.Name, second.Name }));
            Assert.That(newAlliance, Is.EquivalentTo(alliance));
            Assert.That(environment.Camps.AllyLeaderGuildId, Is.EqualTo(guildId));
        });
        if (isOldLeaderInGame)
        {
            Assert.That(first.GuildStatus?.Position, Is.EqualTo(GuildPosition.NormalMember));

            // And back again.
            await LeadAsync(first).ConfigureAwait(false);
            Assert.That(first.GuildStatus?.Position, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(second.GuildStatus?.Position, Is.EqualTo(GuildPosition.NormalMember));
        }
    }

    /// <summary>
    /// Tests that a player who is a normal member of a bot guild leaves it to lead the alliance.
    /// </summary>
    [Test]
    public async ValueTask MemberOfOtherGuildLeavesItAsync()
    {
        var environment = await CreateAsync().ConfigureAwait(false);
        var player = await environment.AddHumanAsync("First").ConfigureAwait(false);
        var botGuild = environment.Camps.GetGuilds(BotCamp.Enemy)[0];
        await environment.GuildServer.CreateGuildMemberAsync(botGuild.Id, player.SelectedCharacter!.Id, player.Name, GuildPosition.NormalMember, environment.Context.Id).ConfigureAwait(false);
        Assert.That(player.GuildStatus?.GuildId, Is.EqualTo(botGuild.Id));

        await LeadAsync(player).ConfigureAwait(false);

        var oldMembers = await environment.GuildServer.GetGuildListAsync(botGuild.Id).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.GuildStatus?.GuildId, Is.Not.EqualTo(botGuild.Id));
            Assert.That(player.GuildStatus?.Position, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(oldMembers.Select(member => member.PlayerName), Does.Not.Contain(player.Name));
            Assert.That(oldMembers, Is.Not.Empty);
        });
    }

    /// <summary>
    /// Tests that the master of another guild keeps it, because it would be disbanded otherwise.
    /// </summary>
    [Test]
    public async ValueTask MasterOfOtherGuildIsRefusedAsync()
    {
        var environment = await CreateAsync().ConfigureAwait(false);
        var player = await environment.AddHumanGuildMasterAsync("Master", "Own").ConfigureAwait(false);
        var guild = player.GuildStatus;

        var result = await environment.PlugIn.TakeOverAllyLeadershipAsync(environment.Context, player).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo((AllyLeadershipResult.IsMasterOfOtherGuild, "Own")));
        Assert.That(player.GuildStatus, Is.SameAs(guild));
        Assert.That(await environment.GuildServer.GuildExistsAsync(GuildName).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// Tests that the leader doesn't change during a guild war.
    /// </summary>
    [Test]
    public async ValueTask LeaderStaysDuringGuildWarAsync()
    {
        var environment = await CreateAsync().ConfigureAwait(false);
        var first = await environment.AddHumanAsync("First").ConfigureAwait(false);
        var second = await environment.AddHumanAsync("Second").ConfigureAwait(false);
        await LeadAsync(first).ConfigureAwait(false);
        await environment.RequestWarAsync(first, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        Assert.That(first.GuildWarContext, Is.Not.Null);

        var result = await environment.PlugIn.TakeOverAllyLeadershipAsync(environment.Context, second).ConfigureAwait(false);

        Assert.That(result.Result, Is.EqualTo(AllyLeadershipResult.IsAtWar));
        Assert.That(second.GuildStatus, Is.Null);
        Assert.That(first.GuildStatus?.Position, Is.EqualTo(GuildPosition.GuildMaster));
    }

    /// <summary>
    /// Tests that the command does nothing when no guild name, or a too long one is configured.
    /// </summary>
    /// <param name="name">The configured name.</param>
    [TestCase("")]
    [TestCase("  ")]
    [TestCase("TooLongName")]
    public async ValueTask UnusableNameSwitchesCommandOffAsync(string name)
    {
        var environment = await CreateAsync(new BotGuildConfiguration { PlayerGuildName = name }).ConfigureAwait(false);
        var player = await environment.AddHumanAsync("First").ConfigureAwait(false);

        var result = await environment.PlugIn.TakeOverAllyLeadershipAsync(environment.Context, player).ConfigureAwait(false);

        Assert.That(result.Result, Is.EqualTo(AllyLeadershipResult.NotAvailable));
        Assert.That(player.GuildStatus, Is.Null);
    }

    /// <summary>
    /// Tests that the bots don't found the guild of the players, when its name is also in their lists.
    /// </summary>
    [Test]
    public void BotsDoNotUseTheNameOfThePlayersGuild()
    {
        var configuration = new BotGuildConfiguration { AllyGuildNames = "Aurora, justice", EnemyGuildNames = "Justice, Nemesis" };

        Assert.That(configuration.GetGuildNames(BotCamp.Ally), Is.EqualTo(new[] { "Aurora" }));
        Assert.That(configuration.GetGuildNames(BotCamp.Enemy), Is.EqualTo(new[] { "Nemesis" }));
    }

    private static ValueTask LeadAsync(Player player) => new LeaderChatCommandPlugIn().HandleCommandAsync(player, "/leader");

    private static async ValueTask<BotGuildTestEnvironment> CreateAsync(BotGuildConfiguration? configuration = null)
    {
        var environment = BotGuildTestEnvironment.Create(configuration);
        await environment.AddBotsAsync(40, 100, 300).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        return environment;
    }
}
