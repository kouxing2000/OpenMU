// <copyright file="BotGuildCommandTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views.Guild;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests for the ways in which a guild master deals with the bot guilds: recruiting bots, asking for an
/// alliance, and requests to a bot.
/// </summary>
[TestFixture]
internal class BotGuildCommandTest
{
    /// <summary>
    /// Tests that a bot of the ally camp changes to the guild of the player, and that it stays there
    /// when the guilds are completed the next time.
    /// </summary>
    [Test]
    public async ValueTask RecruitTakesNamedBotAsync()
    {
        var (environment, bots, player) = await CreateAsync().ConfigureAwait(false);
        var recruit = GetMembers(environment, bots, BotCamp.Ally)[0];
        var oldGuild = recruit.GuildStatus!.GuildId;

        await new RecruitChatCommandPlugIn().HandleCommandAsync(player, $"/recruit {recruit.Name.ToLowerInvariant()}").ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);

        var members = await environment.GuildServer.GetGuildListAsync(player.GuildStatus!.GuildId).ConfigureAwait(false);
        var oldMembers = await environment.GuildServer.GetGuildListAsync(oldGuild).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(recruit.GuildStatus.GuildId, Is.EqualTo(player.GuildStatus.GuildId));
            Assert.That(recruit.GuildStatus.Position, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(members.Select(member => member.PlayerName), Is.EquivalentTo(new[] { player.Name, recruit.Name }));
            Assert.That(oldMembers.Select(member => member.PlayerName), Does.Not.Contain(recruit.Name));
        });
    }

    /// <summary>
    /// Tests that without a name, a bot of the own party is preferred to a closer one.
    /// </summary>
    [Test]
    public async ValueTask RecruitPrefersOwnPartyAsync()
    {
        var (environment, bots, player) = await CreateAsync().ConfigureAwait(false);
        var companion = GetMembers(environment, bots, BotCamp.Ally)[^1];
        await companion.MoveAsync(new Pathfinding.Point(150, 150)).ConfigureAwait(false);
        var party = environment.Context.PartyManager.CreateParty();
        await party.AddAsync(player).ConfigureAwait(false);
        await party.AddAsync(companion).ConfigureAwait(false);

        var (result, bot) = await new BotGuildRecruiter(environment.Context, environment.Camps).RecruitAsync(player, null).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(BotRecruitmentResult.Success));
        Assert.That(bot, Is.SameAs(companion));
    }

    /// <summary>
    /// Tests that without a name, the closest bot is taken.
    /// </summary>
    [Test]
    public async ValueTask RecruitTakesClosestBotAsync()
    {
        var (environment, bots, player) = await CreateAsync().ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.MoveAsync(new Pathfinding.Point(150, 150)).ConfigureAwait(false);
        }

        var closest = GetMembers(environment, bots, BotCamp.Ally)[2];
        await closest.MoveAsync(new Pathfinding.Point(110, 110)).ConfigureAwait(false);

        var (_, recruit) = await new BotGuildRecruiter(environment.Context, environment.Camps).RecruitAsync(player, null).ConfigureAwait(false);

        Assert.That(recruit, Is.SameAs(closest));
    }

    /// <summary>
    /// Tests that a bot isn't taken when there's a reason against it.
    /// </summary>
    [Test]
    public async ValueTask RecruitIsRefusedAsync()
    {
        var (environment, bots, player) = await CreateAsync().ConfigureAwait(false);
        var recruiter = new BotGuildRecruiter(environment.Context, environment.Camps);
        var allies = GetMembers(environment, bots, BotCamp.Ally);
        var enemy = GetMembers(environment, bots, BotCamp.Enemy)[0];
        var master = await environment.GetMasterAsync(environment.Camps.GetGuilds(BotCamp.Ally)[0]).ConfigureAwait(false);
        await recruiter.RecruitAsync(player, allies[0].Name).ConfigureAwait(false);

        await AssertRefusedAsync("Nobody", BotRecruitmentResult.NotFound).ConfigureAwait(false);
        await AssertRefusedAsync(player.Name, BotRecruitmentResult.NotFound).ConfigureAwait(false);
        await AssertRefusedAsync(enemy.Name, BotRecruitmentResult.IsEnemy).ConfigureAwait(false);
        await AssertRefusedAsync(master.Name, BotRecruitmentResult.IsGuildMaster).ConfigureAwait(false);
        await AssertRefusedAsync(allies[0].Name, BotRecruitmentResult.IsMember).ConfigureAwait(false);

        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        var fighter = allies.First(bot => bot.GuildWarContext is not null && bot.GuildStatus!.GuildId != player.GuildStatus!.GuildId);
        await AssertRefusedAsync(fighter.Name, BotRecruitmentResult.IsAtWar).ConfigureAwait(false);

        async ValueTask AssertRefusedAsync(string name, BotRecruitmentResult expected)
        {
            var (result, _) = await recruiter.RecruitAsync(player, name).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(expected), name);
        }
    }

    /// <summary>
    /// Tests that only the guild which leads the ally camp can take its bots, and only its master.
    /// </summary>
    [Test]
    public async ValueTask RecruitIsForTheLeadingGuildMasterAsync()
    {
        var (environment, bots, _) = await CreateAsync().ConfigureAwait(false);
        var otherMaster = await environment.AddHumanGuildMasterAsync("Other", "Others").ConfigureAwait(false);
        var guildless = await environment.AddHumanAsync("Nobody").ConfigureAwait(false);
        var ally = GetMembers(environment, bots, BotCamp.Ally)[0];
        var guild = ally.GuildStatus;
        var recruiter = new BotGuildRecruiter(environment.Context, environment.Camps);

        Assert.That((await recruiter.RecruitAsync(otherMaster, ally.Name).ConfigureAwait(false)).Result, Is.EqualTo(BotRecruitmentResult.CampIsTaken));
        await new RecruitChatCommandPlugIn().HandleCommandAsync(guildless, $"/recruit {ally.Name}").ConfigureAwait(false);
        Assert.That(ally.GuildStatus, Is.SameAs(guild));
    }

    /// <summary>
    /// Tests that '/ally' brings the guilds of the ally camp into the alliance, when they don't join on
    /// their own.
    /// </summary>
    [Test]
    public async ValueTask AllyBringsTheWholeCampAsync()
    {
        var (environment, _, player) = await CreateAsync(new BotGuildConfiguration { JoinPlayerAlliance = false }).ConfigureAwait(false);
        Assert.That(await environment.GetAllianceAsync(player.GuildStatus!.GuildId).ConfigureAwait(false), Has.Count.LessThan(2));

        await new AllyChatCommandPlugIn().HandleCommandAsync(player, "/ally").ConfigureAwait(false);

        var expected = environment.Camps.GetGuilds(BotCamp.Ally).Select(guild => guild.Id).Append(player.GuildStatus.GuildId);
        Assert.That(await environment.GetAllianceAsync(player.GuildStatus.GuildId).ConfigureAwait(false), Is.EquivalentTo(expected));
    }

    /// <summary>
    /// Tests that '/ally' with a name asks this guild, whose master agrees after some seconds.
    /// </summary>
    /// <param name="isAccepting">Whether the bots accept alliances.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask AllyAsksOneGuildAsync(bool isAccepting)
    {
        var (environment, _, player) = await CreateAsync(new BotGuildConfiguration { JoinPlayerAlliance = false, AcceptAlliances = isAccepting }).ConfigureAwait(false);
        var guild = environment.Camps.GetGuilds(BotCamp.Ally)[1];
        var botMaster = await environment.GetMasterAsync(guild).ConfigureAwait(false);

        await new AllyChatCommandPlugIn().HandleCommandAsync(player, $"/ally {guild.Name}").ConfigureAwait(false);
        await BotGuildAnswerHandler.ProcessAsync(botMaster, DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(await environment.GetAllianceAsync(player.GuildStatus!.GuildId).ConfigureAwait(false), Does.Not.Contain(guild.Id));

        await BotGuildAnswerHandler.ProcessAsync(botMaster, DateTime.UtcNow.AddSeconds(5)).ConfigureAwait(false);
        var alliance = await environment.GetAllianceAsync(player.GuildStatus.GuildId).ConfigureAwait(false);
        Assert.That(alliance, isAccepting ? Is.EquivalentTo(new[] { player.GuildStatus.GuildId, guild.Id }) : Does.Not.Contain(guild.Id));
    }

    /// <summary>
    /// Tests that a guild of the enemy camp is no possible ally, neither by the command nor when its
    /// master is asked directly.
    /// </summary>
    [Test]
    public async ValueTask EnemyGuildIsNoAllyAsync()
    {
        var (environment, _, player) = await CreateAsync(new BotGuildConfiguration { JoinPlayerAlliance = false }).ConfigureAwait(false);

        // It's a guild which isn't the master of the enemy alliance, and the master of it.
        foreach (var guild in environment.Camps.GetGuilds(BotCamp.Enemy))
        {
            var botMaster = await environment.GetMasterAsync(guild).ConfigureAwait(false);
            await new AllyChatCommandPlugIn().HandleCommandAsync(player, $"/ally {guild.Name}").ConfigureAwait(false);
            Assert.That(botMaster.PendingGuildAnswers, Is.Empty);

            await new GuildRelationshipChangeAction().RequestAsync(player, botMaster, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join).ConfigureAwait(false);
            await BotGuildAnswerHandler.ProcessAsync(botMaster, DateTime.UtcNow.AddSeconds(5)).ConfigureAwait(false);
            Assert.That(await environment.GetAllianceAsync(player.GuildStatus!.GuildId).ConfigureAwait(false), Does.Not.Contain(guild.Id));
        }
    }

    /// <summary>
    /// Tests that a bot declines the request for a hostility.
    /// </summary>
    [Test]
    public async ValueTask HostilityIsDeclinedAsync()
    {
        var (environment, _, player) = await CreateAsync(new BotGuildConfiguration { JoinPlayerAlliance = false }).ConfigureAwait(false);
        var guild = environment.Camps.GetGuilds(BotCamp.Ally)[0];
        var botMaster = await environment.GetMasterAsync(guild).ConfigureAwait(false);

        await new GuildRelationshipChangeAction().RequestAsync(player, botMaster, GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join).ConfigureAwait(false);
        await BotGuildAnswerHandler.ProcessAsync(botMaster, DateTime.UtcNow.AddSeconds(5)).ConfigureAwait(false);

        Assert.That(await environment.GuildServer.GetGuildRelationshipAsync(player.GuildStatus!.GuildId, guild.Id).ConfigureAwait(false), Is.EqualTo(GuildRelationship.None));
        Assert.That(botMaster.PendingGuildAnswers, Is.Empty);
    }

    /// <summary>
    /// Tests that a player without a guild can join a bot guild, if the configuration allows it, and that
    /// the bot can be asked again after it declined.
    /// </summary>
    /// <param name="isAccepting">Whether the bots accept new members.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask JoinRequestIsAnsweredAsync(bool isAccepting)
    {
        var (environment, _, _) = await CreateAsync(new BotGuildConfiguration { AcceptJoinRequests = isAccepting }).ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Joiner").ConfigureAwait(false);
        var guild = environment.Camps.GetGuilds(BotCamp.Ally)[0];
        var botMaster = await environment.GetMasterAsync(guild).ConfigureAwait(false);

        await new GuildRequestAction().RequestGuildAsync(player, botMaster.Id).ConfigureAwait(false);
        await BotGuildAnswerHandler.ProcessAsync(botMaster, DateTime.UtcNow.AddSeconds(5)).ConfigureAwait(false);

        Assert.That(player.GuildStatus?.GuildId, Is.EqualTo(isAccepting ? guild.Id : (uint?)null));
        Assert.That(botMaster.LastGuildRequester, Is.Null);
    }

    /// <summary>
    /// Tests that no guild without a master stays behind when the bots are deleted, and that the guild
    /// of a player only loses its bots.
    /// </summary>
    [Test]
    public async ValueTask DeletedBotsLeaveTheirGuildsAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        var player = await environment.AddHumanGuildMasterAsync("Hero", "Heroes").ConfigureAwait(false);
        var guildServer = environment.GuildServer;
        var characters = new List<Character>();
        using (var context = environment.Context.PersistenceContextProvider.CreateNewPlayerContext(environment.Context.Configuration))
        {
            foreach (var name in new[] { "BotMaster", "BotMember", "Recruit" })
            {
                var account = context.CreateNew<Account>();
                account.LoginName = name;
                account.IsBot = true;
                var character = context.CreateNew<Character>();
                character.Name = name;
                account.Characters.Add(character);
                characters.Add(character);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await guildServer.CreateGuildAsync("Bots", characters[0].Name, characters[0].Id, new byte[32], environment.Context.Id).ConfigureAwait(false);
        var botGuildId = await guildServer.GetGuildIdByNameAsync("Bots").ConfigureAwait(false);
        await guildServer.CreateGuildMemberAsync(botGuildId, characters[1].Id, characters[1].Name, GuildPosition.NormalMember, environment.Context.Id).ConfigureAwait(false);
        await guildServer.CreateGuildMemberAsync(player.GuildStatus!.GuildId, characters[2].Id, characters[2].Name, GuildPosition.NormalMember, environment.Context.Id).ConfigureAwait(false);

        var deleted = await new BotGenerator(environment.Context, environment.Logger).DeleteAllBotsAsync().ConfigureAwait(false);

        var members = await guildServer.GetGuildListAsync(player.GuildStatus.GuildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.EqualTo(3));
            Assert.That(members.Select(member => member.PlayerName), Is.EqualTo(new[] { player.Name }));
        });
        Assert.That(await guildServer.GuildExistsAsync("Bots").ConfigureAwait(false), Is.False);
    }

    private static async ValueTask<(BotGuildTestEnvironment Environment, List<OfflinePlayer> Bots, Player Player)> CreateAsync(BotGuildConfiguration? configuration = null)
    {
        var environment = BotGuildTestEnvironment.Create(configuration);
        var bots = await environment.AddBotsAsync(40, 100, 300).ConfigureAwait(false);
        var player = await environment.AddHumanGuildMasterAsync("Hero", "Heroes").ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        return (environment, bots, player);
    }

    private static List<OfflinePlayer> GetMembers(BotGuildTestEnvironment environment, IEnumerable<OfflinePlayer> bots, BotCamp camp)
        => bots.Where(bot => bot.GuildStatus is { Position: not GuildPosition.GuildMaster } && environment.Camps.GetCamp(bot) == camp).ToList();
}
