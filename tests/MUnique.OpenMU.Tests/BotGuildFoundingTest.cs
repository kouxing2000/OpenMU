// <copyright file="BotGuildFoundingTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests for the founding of the bot guilds and the alliances of their two camps.
/// </summary>
[TestFixture]
internal class BotGuildFoundingTest
{
    /// <summary>
    /// Tests that 100 bots get split into two camps of the same size and a similar strength, with four
    /// guilds each, and that no bot stays without a guild.
    /// </summary>
    [Test]
    public async ValueTask SplitsAllBotsIntoTwoEqualCampsAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        var bots = await environment.AddBotsAsync(100, 10, 248).ConfigureAwait(false);

        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        var camps = environment.Camps;
        var allies = bots.Where(bot => camps.GetCamp(bot) == BotCamp.Ally).ToList();
        var enemies = bots.Where(bot => camps.GetCamp(bot) == BotCamp.Enemy).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(allies, Has.Count.EqualTo(50));
            Assert.That(enemies, Has.Count.EqualTo(50));
            Assert.That(allies.Average(bot => bot.Level), Is.EqualTo(enemies.Average(bot => bot.Level)).Within(2));
            Assert.That(camps.GetGuilds(BotCamp.Ally), Has.Count.EqualTo(4));
            Assert.That(camps.GetGuilds(BotCamp.Enemy), Has.Count.EqualTo(4));
            Assert.That(camps.Guilds.Select(guild => guild.MemberCount), Is.All.InRange(12, 13));
            Assert.That(
                bots.Where(bot => bot.GuildStatus!.Position == GuildPosition.GuildMaster).Select(bot => bot.Level),
                Is.All.GreaterThanOrEqualTo(BotGuildFounder.MinimumMasterLevel));
            Assert.That(bots.Count(bot => bot.GuildStatus!.Position == GuildPosition.GuildMaster), Is.EqualTo(8));
        });
    }

    /// <summary>
    /// Tests that further passes change nothing, also not when a master is offline for a moment.
    /// </summary>
    [Test]
    public async ValueTask FurtherPassesFoundNothingAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        var bots = await environment.AddBotsAsync(40, 80, 240).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        var guilds = environment.Camps.Guilds;
        var guildOfBots = bots.Select(bot => bot.GuildStatus!.GuildId).ToList();

        await bots.First(bot => bot.GuildStatus!.Position == GuildPosition.GuildMaster).DisconnectAsync().ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        Assert.That(environment.Camps.Guilds, Is.EqualTo(guilds));
        Assert.That(
            bots.Zip(guildOfBots).Where(pair => pair.First.GuildStatus is not null).All(pair => pair.First.GuildStatus!.GuildId == pair.Second),
            Is.True);
    }

    /// <summary>
    /// Tests that the guilds and their camps are recognized after a restart, when the plugin knows nothing yet.
    /// </summary>
    [Test]
    public async ValueTask RecognizesGuildsAfterRestartAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(30, 90, 200).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        var guilds = environment.Camps.Guilds;

        var restarted = new BotGuildPlugIn { Configuration = new BotGuildConfiguration() };
        await restarted.UpdateGuildsAsync(environment.Context, environment.Logger).ConfigureAwait(false);

        Assert.That(restarted.GetCamps(environment.Context).Guilds, Is.EqualTo(guilds));
        Assert.That(restarted.GetCamps(environment.Context).EnemyLeaderGuildId, Is.EqualTo(environment.Camps.EnemyLeaderGuildId));
    }

    /// <summary>
    /// Tests that few suitable masters lead to fewer and bigger guilds, equally for both camps.
    /// </summary>
    [Test]
    public async ValueTask FewMastersLeadToFewerGuildsAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        var bots = await environment.AddBotsAsync(20, 10, 90).ConfigureAwait(false);
        for (var i = 0; i < 3; i++)
        {
            bots.Add(await environment.AddBotAsync($"Strong{i}", 120 + i).ConfigureAwait(false));
        }

        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(environment.Camps.GetGuilds(BotCamp.Ally), Has.Count.EqualTo(1));
            Assert.That(environment.Camps.GetGuilds(BotCamp.Enemy), Has.Count.EqualTo(1));
            Assert.That(bots.All(bot => bot.GuildStatus is not null), Is.True);
        });
    }

    /// <summary>
    /// Tests that no guild is founded when no bot has the level for it.
    /// </summary>
    [Test]
    public async ValueTask WithoutMasterThereIsNoGuildAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        var bots = await environment.AddBotsAsync(10, 10, 99).ConfigureAwait(false);

        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        Assert.That(environment.Camps.Guilds, Is.Empty);
        Assert.That(bots.All(bot => bot.GuildStatus is null), Is.True);
    }

    /// <summary>
    /// Tests that a bot which comes into the game later joins the smaller camp.
    /// </summary>
    [Test]
    public async ValueTask LaterBotsFillTheSmallerCampAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(21, 100, 200).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        var sizes = Enum.GetValues<BotCamp>().ToDictionary(camp => camp, camp => environment.Camps.GetGuilds(camp).Sum(guild => guild.MemberCount));
        var smallerCamp = sizes[BotCamp.Ally] < sizes[BotCamp.Enemy] ? BotCamp.Ally : BotCamp.Enemy;

        var lateBot = await environment.AddBotAsync("LateBot", 15).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        Assert.That(Math.Abs(sizes[BotCamp.Ally] - sizes[BotCamp.Enemy]), Is.EqualTo(1));
        Assert.That(environment.Camps.GetCamp(lateBot), Is.EqualTo(smallerCamp));
    }

    /// <summary>
    /// Tests that the guild of a player is left alone, even when it has one of the configured names, and
    /// that a bot in the guild of a player stays there.
    /// </summary>
    [Test]
    public async ValueTask LeavesGuildsOfPlayersAloneAsync()
    {
        var environment = BotGuildTestEnvironment.Create(new BotGuildConfiguration { JoinPlayerAlliance = false });
        var player = await environment.AddHumanGuildMasterAsync("Human", "Aurora").ConfigureAwait(false);
        var bots = await environment.AddBotsAsync(20, 100, 200).ConfigureAwait(false);
        await environment.GuildServer.CreateGuildMemberAsync(player.GuildStatus!.GuildId, bots[0].SelectedCharacter!.Id, bots[0].Name, GuildPosition.NormalMember, 0).ConfigureAwait(false);

        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(environment.Camps.FindGuild("Aurora"), Is.Null);
            Assert.That(environment.Camps.GetGuilds(BotCamp.Ally), Has.Count.EqualTo(4));
            Assert.That(bots[0].GuildStatus!.GuildId, Is.EqualTo(player.GuildStatus!.GuildId));
            Assert.That(environment.Camps.GetCamp(player), Is.Null);
        });
    }

    /// <summary>
    /// Tests that the enemy camp forms its alliance at once, while the ally camp waits for a player.
    /// </summary>
    [Test]
    public async ValueTask OnlyTheEnemyCampFormsAnAllianceAloneAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(20, 100, 200).ConfigureAwait(false);

        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        var camps = environment.Camps;
        var enemies = camps.GetGuilds(BotCamp.Enemy).Select(guild => guild.Id).ToList();
        Assert.That(await environment.GetAllianceAsync(camps.EnemyLeaderGuildId).ConfigureAwait(false), Is.EquivalentTo(enemies));
        Assert.That(camps.AllyLeaderGuildId, Is.Zero);
        foreach (var guild in camps.GetGuilds(BotCamp.Ally))
        {
            Assert.That(await environment.GetAllianceAsync(guild.Id).ConfigureAwait(false), Is.Empty);
        }
    }

    /// <summary>
    /// Tests that the ally camp joins the alliance of the first player's guild, that it's full with five
    /// guilds then, and that both alliances are hostile to each other.
    /// </summary>
    [Test]
    public async ValueTask AllyCampJoinsTheFirstGuildOfAPlayerAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(20, 100, 200).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        var first = await environment.AddHumanGuildMasterAsync("First", "FirstG").ConfigureAwait(false);
        var second = await environment.AddHumanGuildMasterAsync("Second", "SecondG").ConfigureAwait(false);

        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        var camps = environment.Camps;
        var firstGuildId = first.GuildStatus!.GuildId;
        var alliance = await environment.GetAllianceAsync(firstGuildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(alliance, Is.EquivalentTo(camps.GetGuilds(BotCamp.Ally).Select(guild => guild.Id).Append(firstGuildId)));
            Assert.That(alliance, Has.Count.EqualTo(BotGuildTestEnvironment.MaximumAllianceSize));
            Assert.That(camps.AllyLeaderGuildId, Is.EqualTo(firstGuildId));
            Assert.That(camps.GetCamp(first), Is.EqualTo(BotCamp.Ally));
            Assert.That(camps.GetCamp(second), Is.Null);
            Assert.That(camps.GetGuilds(BotCamp.Enemy).All(enemy => environment.Context.AreGuildsRival(firstGuildId, enemy.Id)), Is.True);
            Assert.That(environment.Context.AreGuildsRival(second.GuildStatus!.GuildId, camps.EnemyLeaderGuildId), Is.False);
        });
        Assert.That(await environment.GetAllianceAsync(second.GuildStatus!.GuildId).ConfigureAwait(false), Is.Empty);
        Assert.That((await environment.GuildServer.GetGuildAsync(firstGuildId).ConfigureAwait(false))!.Hostility, Is.Null, "The direct hostility of the player's guild stays free.");
    }

    /// <summary>
    /// Tests that the alliance never gets bigger than the maximum, when the player already has an ally.
    /// </summary>
    [Test]
    public async ValueTask AllyCampRespectsTheMaximumAllianceSizeAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(20, 100, 200).ConfigureAwait(false);
        var first = await environment.AddHumanGuildMasterAsync("First", "FirstG").ConfigureAwait(false);
        var friend = await environment.AddHumanGuildMasterAsync("Friend", "FriendG").ConfigureAwait(false);
        await environment.GuildServer.CreateAllianceAsync(first.GuildStatus!.GuildId, friend.GuildStatus!.GuildId).ConfigureAwait(false);

        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        var alliance = await environment.GetAllianceAsync(first.GuildStatus!.GuildId).ConfigureAwait(false);
        Assert.That(alliance, Has.Count.EqualTo(BotGuildTestEnvironment.MaximumAllianceSize));
        Assert.That(alliance, Does.Contain(friend.GuildStatus!.GuildId));
    }

    /// <summary>
    /// Tests that the settings switch the automatic alliance and the hostility off.
    /// </summary>
    [Test]
    public async ValueTask SettingsSwitchAllianceAndHostilityOffAsync()
    {
        var environment = BotGuildTestEnvironment.Create(new BotGuildConfiguration { JoinPlayerAlliance = false, AreCampsHostile = false });
        await environment.AddBotsAsync(20, 100, 200).ConfigureAwait(false);
        var player = await environment.AddHumanGuildMasterAsync("First", "FirstG").ConfigureAwait(false);

        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        var camps = environment.Camps;
        Assert.That(await environment.GetAllianceAsync(player.GuildStatus!.GuildId).ConfigureAwait(false), Is.Empty);
        Assert.That(environment.Context.AreGuildsRival(camps.GetGuilds(BotCamp.Ally)[0].Id, camps.EnemyLeaderGuildId), Is.False);
    }

    /// <summary>
    /// Tests that every bot, also the weakest one, gets a guild with at most one more member than the others.
    /// </summary>
    [Test]
    public void NewMembersEvenTheGuildSizesOut()
    {
        Assert.That(BotGuildPlanner.GetNewMembersPerGuild([1, 1, 1, 1], 46), Is.EqualTo(new[] { 12, 12, 11, 11 }));
        Assert.That(BotGuildPlanner.GetNewMembersPerGuild([5, 1], 2), Is.EqualTo(new[] { 0, 2 }));
    }

    /// <summary>
    /// Tests that an emblem has the size of the original game and only depends on the name.
    /// </summary>
    [Test]
    public void EmblemFollowsFromTheName()
    {
        var emblem = BotGuildEmblem.Create("Aurora");

        Assert.That(emblem, Has.Length.EqualTo(32));
        Assert.That(BotGuildEmblem.Create("Aurora"), Is.EqualTo(emblem));
        Assert.That(BotGuildEmblem.Create("Nemesis"), Is.Not.EqualTo(emblem));
    }

    /// <summary>
    /// Tests that the default names fit into a guild name and that no name belongs to both camps.
    /// </summary>
    [Test]
    public void DefaultNamesAreUsable()
    {
        var configuration = new BotGuildConfiguration();
        var names = configuration.GetGuildNames(BotCamp.Ally).Concat(configuration.GetGuildNames(BotCamp.Enemy)).ToList();

        Assert.That(names, Has.Count.EqualTo(16));
        Assert.That(names, Is.Unique);
    }
}
