// <copyright file="BotGatheringTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.Pathfinding;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests for the bots which come to a player, because they were called or follow on their own.
/// </summary>
[TestFixture]
internal class BotGatheringTest
{
    private static readonly DateTime Start = DateTime.UtcNow;

    /// <summary>
    /// Tests that a call of a normal player brings all bots, regardless of their level, spread over
    /// about half a minute.
    /// </summary>
    [Test]
    public async ValueTask CallBringsBotsOfAllLevelsAsync()
    {
        var (environment, bots, player) = await CreateAsync(60, 1, 300).ConfigureAwait(false);

        var result = await new BotGatheringHandler(environment.Context).GatherAsync(player, Start).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(new BotGatheringResult(true, 60, 0, 0, 0)));
            Assert.That(bots.Select(bot => bot.Gathering?.Player), Is.All.SameAs(player));
            Assert.That(bots.Select(bot => bot.Gathering?.ArriveAtUtc), Is.All.InRange(Start, Start.AddSeconds(30)));
            Assert.That(bots.Select(bot => bot.Gathering?.ArriveAtUtc).Distinct().Count(), Is.GreaterThan(30));
        });
    }

    /// <summary>
    /// Tests that the bots arrive around the player on another map, each on its own place.
    /// </summary>
    [Test]
    public async ValueTask BotsArriveAroundThePlayerAsync()
    {
        var (environment, bots, player) = await CreateAsync(40, 1, 300).ConfigureAwait(false);
        var otherMap = await environment.GetMapAsync(1).ConfigureAwait(false);
        await environment.MoveToMapAsync(player, otherMap).ConfigureAwait(false);
        await new BotGatheringHandler(environment.Context).GatherAsync(player, Start.AddMinutes(-1)).ConfigureAwait(false);

        foreach (var bot in bots)
        {
            await using var navigator = new BotNavigator(bot);
            Assert.That(await navigator.TryGatherAsync(bot.CurrentMap!, false, false, CancellationToken.None).ConfigureAwait(false), Is.True);
        }

        Assert.Multiple(() =>
        {
            Assert.That(bots.Select(bot => bot.CurrentMap), Is.All.SameAs(otherMap));
            Assert.That(bots.Select(bot => bot.GetDistanceTo(player.Position)), Is.All.InRange(12, 25));
            Assert.That(bots.Select(bot => bot.Position).Distinct().Count(), Is.EqualTo(bots.Count));
        });
    }

    /// <summary>
    /// Tests that a bot goes on with its routine until it's its turn to come.
    /// </summary>
    [Test]
    public async ValueTask BotDoesNotSetOutBeforeItsTurnAsync()
    {
        var (environment, bots, player) = await CreateAsync(1, 100, 100).ConfigureAwait(false);
        await new BotGatheringHandler(environment.Context).GatherAsync(player, DateTime.UtcNow.AddMinutes(1)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bots[0]);

        Assert.That(await navigator.TryGatherAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// Tests that a bot which strayed too far from the player walks back.
    /// </summary>
    [Test]
    public async ValueTask StrayBotWalksBackAsync()
    {
        var (environment, bots, player) = await CreateAsync(1, 100, 100).ConfigureAwait(false);
        await new BotGatheringHandler(environment.Context).GatherAsync(player, Start.AddMinutes(-1)).ConfigureAwait(false);
        await bots[0].MoveAsync(new Point(140, 100)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bots[0]);

        await navigator.TryGatherAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);
        await navigator.TryGatherAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);

        Assert.That(bots[0].IsWalking, Is.True);
        Assert.That(bots[0].WalkTarget.X, Is.LessThan(140));
    }

    /// <summary>
    /// Tests that the bots return to their routine two minutes after the player left the map, and don't
    /// follow because of the call.
    /// </summary>
    [Test]
    public async ValueTask CallEndsAfterThePlayerLeftTheMapAsync()
    {
        var (environment, bots, player) = await CreateAsync(5, 100, 200).ConfigureAwait(false);
        var handler = new BotGatheringHandler(environment.Context);
        await handler.GatherAsync(player, Start).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Off, Start.AddHours(1)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Not.Null);

        await environment.MoveToMapAsync(player, await environment.GetMapAsync(1).ConfigureAwait(false)).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Off, Start.AddHours(1).AddSeconds(1)).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Off, Start.AddHours(1).AddSeconds(100)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering?.Map), Is.All.SameAs(environment.Map));

        await handler.UpdateAsync(BotFollowMode.Off, Start.AddHours(1).AddSeconds(122)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Null);
    }

    /// <summary>
    /// Tests that '/gather off' releases the bots at once.
    /// </summary>
    [Test]
    public async ValueTask CommandCallsAndReleasesTheBotsAsync()
    {
        var (environment, bots, player) = await CreateAsync(5, 100, 200).ConfigureAwait(false);
        environment.Context.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration { Enabled = true };
        var command = new GatherChatCommandPlugIn();

        await command.HandleCommandAsync(player, "/gather").ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Not.Null);

        await command.HandleCommandAsync(player, "/gather off").ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Null);
    }

    /// <summary>
    /// Tests that the latest call wins.
    /// </summary>
    [Test]
    public async ValueTask LatestCallWinsAsync()
    {
        var (environment, bots, player) = await CreateAsync(5, 100, 200).ConfigureAwait(false);
        var otherPlayer = await environment.AddHumanAsync("Other").ConfigureAwait(false);
        var handler = new BotGatheringHandler(environment.Context);

        await handler.GatherAsync(player, Start).ConfigureAwait(false);
        await handler.GatherAsync(otherPlayer, Start).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Off, Start.AddSeconds(1)).ConfigureAwait(false);

        Assert.That(bots.Select(bot => bot.Gathering?.Player), Is.All.SameAs(otherPlayer));
    }

    /// <summary>
    /// Tests that the bots don't come to a map which is forbidden for them, or on which an event takes place.
    /// </summary>
    /// <param name="isEventMap">Whether it's the map of an event; otherwise, it's a forbidden one.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask CallIsRefusedOnSpecialMapsAsync(bool isEventMap)
    {
        var (environment, bots, player) = await CreateAsync(5, 100, 200).ConfigureAwait(false);
        if (isEventMap)
        {
            var miniGame = new BasicModel.MiniGameDefinition { Entrance = new BasicModel.ExitGate { Map = environment.Map.Definition } };
            Mock.Get(environment.Context.Configuration).Setup(configuration => configuration.MiniGameDefinitions).Returns([miniGame]);
        }
        else
        {
            var configuration = new BotConfiguration { Enabled = true };
            configuration.MapsForbiddenForBots.Add(environment.Map.Definition);
            environment.Context.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = configuration;
        }

        var result = await new BotGatheringHandler(environment.Context).GatherAsync(player, Start).ConfigureAwait(false);

        Assert.That(result.IsPossible, Is.False);
        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Null);
    }

    /// <summary>
    /// Tests that a bot in a party with a player stays there, and that the fighters of a guild war are
    /// counted as staying behind.
    /// </summary>
    [Test]
    public async ValueTask WarAndPartyWithPlayerTakePrecedenceAsync()
    {
        var environment = BotGuildTestEnvironment.Create(new BotGuildConfiguration { MaximumWarFighters = 4 });
        var bots = await environment.AddBotsAsync(20, 100, 200).ConfigureAwait(false);
        var player = await environment.AddHumanGuildMasterAsync("Hero", "Heroes").ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        var companion = bots.First(bot => bot.Battle is null);
        var party = environment.Context.PartyManager.CreateParty();
        await party.AddAsync(await environment.AddHumanAsync("Other").ConfigureAwait(false)).ConfigureAwait(false);
        await party.AddAsync(companion).ConfigureAwait(false);

        var result = await new BotGatheringHandler(environment.Context).GatherAsync(player, Start).ConfigureAwait(false);

        // 4 against 4, and the player is one of them.
        Assert.That(result, Is.EqualTo(new BotGatheringResult(true, 12, 7, 1, 0)));
        Assert.That(companion.Gathering, Is.Null);
    }

    /// <summary>
    /// Tests that a bot gives up when monsters killed it three times within ten minutes on the map of the
    /// player, but not when it died elsewhere or over a longer time.
    /// </summary>
    [Test]
    public async ValueTask BotGivesUpAfterThreeDeathsAsync()
    {
        var (environment, _, player) = await CreateAsync(0, 100, 100).ConfigureAwait(false);
        var otherMap = await environment.GetMapAsync(1).ConfigureAwait(false);
        var order = new BotGathering(player, environment.Map, BotFollowMode.Everyone, Start);

        order.RegisterMonsterDeath(otherMap, Start);
        order.RegisterMonsterDeath(environment.Map, Start);
        order.RegisterMonsterDeath(environment.Map, Start.AddMinutes(6));
        order.RegisterMonsterDeath(environment.Map, Start.AddMinutes(12));
        Assert.That(order.HasGivenUp, Is.False);

        order.RegisterMonsterDeath(environment.Map, Start.AddMinutes(14));
        Assert.That(order.HasGivenUp, Is.True);
    }

    /// <summary>
    /// Tests that the bots don't come on their own when following is switched off.
    /// </summary>
    [Test]
    public async ValueTask NobodyFollowsByDefaultAsync()
    {
        var (environment, bots, _) = await CreateAsync(5, 100, 200).ConfigureAwait(false);
        var handler = new BotGatheringHandler(environment.Context);

        await handler.UpdateAsync(new BotConfiguration().FollowMode, Start).ConfigureAwait(false);
        await handler.UpdateAsync(new BotConfiguration().FollowMode, Start.AddMinutes(1)).ConfigureAwait(false);

        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Null);
    }

    /// <summary>
    /// Tests that the bots follow after the player stayed on a map for some seconds, also to the next
    /// map, and that a bot which gave up tries it again there.
    /// </summary>
    [Test]
    public async ValueTask BotsFollowFromMapToMapAsync()
    {
        var (environment, bots, player) = await CreateAsync(5, 1, 200).ConfigureAwait(false);
        var otherMap = await environment.GetMapAsync(1).ConfigureAwait(false);
        var handler = new BotGatheringHandler(environment.Context);

        await handler.UpdateAsync(BotFollowMode.Everyone, Start).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(5)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Null);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(10)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering?.Map), Is.All.SameAs(environment.Map));
        for (var i = 0; i < 3; i++)
        {
            bots[0].Gathering!.RegisterMonsterDeath(environment.Map, Start.AddSeconds(20));
        }

        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(30)).ConfigureAwait(false);
        Assert.That(bots[0].Gathering!.HasGivenUp, Is.True);

        await environment.MoveToMapAsync(player, otherMap).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(40)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering?.Map), Is.All.SameAs(environment.Map));
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(50)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Gathering?.Map), Is.All.SameAs(otherMap));
        Assert.That(bots[0].Gathering!.HasGivenUp, Is.False);
    }

    /// <summary>
    /// Tests that the bots return to their routine two minutes after the last player left the game, and
    /// at once when following is switched off.
    /// </summary>
    /// <param name="isSwitchedOff">Whether following is switched off; otherwise, the player leaves.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask FollowingEndsAsync(bool isSwitchedOff)
    {
        var (environment, bots, player) = await CreateAsync(5, 1, 200).ConfigureAwait(false);
        var handler = new BotGatheringHandler(environment.Context);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(10)).ConfigureAwait(false);

        if (isSwitchedOff)
        {
            await handler.UpdateAsync(BotFollowMode.Off, Start.AddSeconds(11)).ConfigureAwait(false);
        }
        else
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(20)).ConfigureAwait(false);
            await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(130)).ConfigureAwait(false);
            Assert.That(bots.Select(bot => bot.Gathering), Is.All.Not.Null);
            await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(141)).ConfigureAwait(false);
        }

        Assert.That(bots.Select(bot => bot.Gathering), Is.All.Null);
    }

    /// <summary>
    /// Tests that several players get the same number of bots.
    /// </summary>
    [Test]
    public async ValueTask PlayersShareTheBotsEvenlyAsync()
    {
        var (environment, bots, player) = await CreateAsync(9, 1, 200).ConfigureAwait(false);
        var handler = new BotGatheringHandler(environment.Context);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(10)).ConfigureAwait(false);
        Assert.That(bots.Count(bot => ReferenceEquals(bot.Gathering?.Player, player)), Is.EqualTo(9));

        var otherPlayer = await environment.AddHumanAsync("Other").ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(20)).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.Everyone, Start.AddSeconds(30)).ConfigureAwait(false);

        Assert.That(bots.Count(bot => ReferenceEquals(bot.Gathering?.Player, player)), Is.EqualTo(5));
        Assert.That(bots.Count(bot => ReferenceEquals(bot.Gathering?.Player, otherPlayer)), Is.EqualTo(4));
    }

    /// <summary>
    /// Tests that only the bots follow which can hunt the monsters around the player and may enter the
    /// map, if the configuration says so.
    /// </summary>
    [Test]
    public async ValueTask OnlyStrongBotsFollowAsync()
    {
        var (environment, bots, player) = await CreateAsync(3, 10, 210).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.SkillList!.AddLearnedSkillAsync(new TestSkill { AttackDamage = 100 }).ConfigureAwait(false);
        }

        var map = environment.Map.Definition;
        map.MonsterSpawns.Add(CreateSpawn(map, 100));

        // The strongest one can't get to the map, because there is no warp to it.
        await environment.MoveToMapAsync(bots[2], await environment.GetMapAsync(1).ConfigureAwait(false)).ConfigureAwait(false);
        var handler = new BotGatheringHandler(environment.Context);
        await handler.UpdateAsync(BotFollowMode.StrongEnough, Start).ConfigureAwait(false);
        await handler.UpdateAsync(BotFollowMode.StrongEnough, Start.AddSeconds(10)).ConfigureAwait(false);

        Assert.That(bots.Select(bot => bot.Gathering?.Player), Is.EqualTo(new[] { null, player, null }));
    }

    private static async ValueTask<(BotGuildTestEnvironment Environment, List<OfflinePlayer> Bots, Player Player)> CreateAsync(int botCount, int minimumLevel, int maximumLevel)
    {
        var environment = BotGuildTestEnvironment.Create(null, typeof(BotFeaturePlugIn));
        var bots = await environment.AddBotsAsync(botCount, minimumLevel, maximumLevel).ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Hero").ConfigureAwait(false);
        return (environment, bots, player);
    }

    private static MonsterSpawnArea CreateSpawn(GameMapDefinition map, float level)
    {
        var monster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 1, ObjectKind = NpcObjectKind.Monster };
        monster.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.Level, Value = level });
        monster.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1 });
        return new BasicModel.MonsterSpawnArea { MonsterDefinition = monster, GameMap = map, X1 = 90, X2 = 110, Y1 = 90, Y2 = 110, Quantity = 5 };
    }

    private sealed class TestSkill : Skill
    {
        public TestSkill()
        {
            this.Requirements = new List<AttributeRequirement>();
            this.ConsumeRequirements = new List<AttributeRequirement>();
            this.QualifiedCharacters = new List<CharacterClass>();
        }
    }
}
