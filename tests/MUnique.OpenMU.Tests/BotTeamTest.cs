// <copyright file="BotTeamTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Tests for the team of bots which a player calls with '/team'.
/// </summary>
[TestFixture]
internal class BotTeamTest
{
    /// <summary>
    /// Tests that the command fills the party of the player with bots of a similar level, and dismisses them.
    /// </summary>
    [Test]
    public async ValueTask CommandFillsThePartyAndDismissesItAsync()
    {
        var (_, bots, player) = await CreateAsync(30, 10, 300).ConfigureAwait(false);
        var command = new TeamChatCommandPlugIn();

        await command.HandleCommandAsync(player, "/team").ConfigureAwait(false);

        var team = bots.Where(bot => bot.IsTeamMember).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(team, Has.Count.EqualTo(4));
            Assert.That(player.Party?.PartyMaster, Is.SameAs(player));
            Assert.That(player.Party?.PartyList.Skip(1), Is.EquivalentTo(team));
            Assert.That(team.Select(bot => Math.Abs(bot.Level - player.Level)), Is.All.LessThan(60));
        });

        await command.HandleCommandAsync(player, "/team off").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Party, Is.Null);
            Assert.That(bots.Select(bot => bot.Party), Is.All.Null);
            Assert.That(bots.Select(bot => bot.IsTeamMember), Is.All.False);
        });
    }

    /// <summary>
    /// Tests that the player sees the level and the stats of each member of the team, but not its own ones, and that the
    /// command doesn't call anybody.
    /// </summary>
    [Test]
    public async ValueTask StatusShowsLevelsAndStatsAsync()
    {
        var (_, bots, player) = await CreateAsync(10, 100, 200).ConfigureAwait(false);
        var command = new TeamChatCommandPlugIn();
        await command.HandleCommandAsync(player, "/team status").ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Party), Is.All.Null);

        var team = (await BotTeamHandler.FormAsync(player, 2).ConfigureAwait(false)).Members;
        var messages = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        messages.Invocations.Clear();
        await command.HandleCommandAsync(player, "/team status").ConfigureAwait(false);

        var texts = messages.Invocations.Select(invocation => (string)invocation.Arguments[0]).ToList();
        TestContext.Out.WriteLine(string.Join(Environment.NewLine, texts));
        Assert.That(texts, Has.Count.EqualTo(2));
        for (var i = 0; i < team.Count; i++)
        {
            Assert.That(texts[i], Does.StartWith(team[i].Name).And.Contains($"level {team[i].Level}").And.Contains($"strength {team[i].Attributes![Stats.BaseStrength]}"));
        }

        Assert.That(player.Party!.PartyList, Has.Count.EqualTo(3));
    }

    /// <summary>
    /// Tests that the player can choose the number of bots, and that a second call fills up the party.
    /// </summary>
    [Test]
    public async ValueTask NumberOfBotsCanBeChosenAsync()
    {
        var (_, bots, player) = await CreateAsync(10, 100, 200).ConfigureAwait(false);

        var first = await BotTeamHandler.FormAsync(player, 2).ConfigureAwait(false);
        Assert.That(first.Members, Has.Count.EqualTo(2));

        var second = await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false);
        Assert.That(second.Members, Has.Count.EqualTo(4));
        Assert.That(second.Members, Is.SupersetOf(first.Members));
        Assert.That(bots.Count(bot => bot.Party is not null), Is.EqualTo(4));
    }

    /// <summary>
    /// Tests that the team gets a healer and different classes, but nobody who is much weaker.
    /// </summary>
    [Test]
    public async ValueTask TeamHasHealerAndDifferentClassesAsync()
    {
        var (environment, _, player) = await CreateAsync(0, 200, 200).ConfigureAwait(false);
        var healerName = Enumerable.Range(0, 100).Select(i => $"Elf{i}").First(name => BotBuild.GetVariant(name) == BotBuild.WantedVariant(true));
        foreach (var name in new[] { "Knight1", "Knight2", "Knight3", "Knight4", "Knight5" })
        {
            SetClass(await environment.AddBotAsync(name, 200).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        }

        var healer = SetClass(await environment.AddBotAsync(healerName, 190).ConfigureAwait(false), BotClassNumbers.FairyElfNumber);
        var lord = SetClass(await environment.AddBotAsync("Lord", 185).ConfigureAwait(false), BotClassNumbers.DarkLordNumber);
        SetClass(await environment.AddBotAsync(healerName + healerName, 5).ConfigureAwait(false), BotClassNumbers.FairyElfNumber);

        var result = await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false);

        Assert.That(result.Members, Has.Count.EqualTo(4));
        Assert.That(result.Members, Does.Contain(healer));
        Assert.That(result.Members, Does.Contain(lord));
        Assert.That(result.Members.Select(bot => bot.Level), Is.All.GreaterThan(100));
    }

    /// <summary>
    /// Tests that an elf who heals comes first, even when she is the only bot of the team, and even when no elf
    /// has a similar level. An archer elf doesn't count.
    /// </summary>
    /// <param name="count">The wanted number of bots.</param>
    [TestCase(1)]
    [TestCase(4)]
    public async ValueTask HealerComesFirstAsync(int count)
    {
        var (environment, _, player) = await CreateAsync(0, 200, 200).ConfigureAwait(false);
        var names = Enumerable.Range(0, 100).Select(i => $"Elf{i}").ToLookup(BotBuild.GetVariant);
        foreach (var name in new[] { "Knight1", "Knight2", "Knight3", "Knight4", "Knight5" })
        {
            SetClass(await environment.AddBotAsync(name, 200).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        }

        SetClass(await environment.AddBotAsync(names[BotBuild.WantedVariant(false)].First(), 200).ConfigureAwait(false), BotClassNumbers.FairyElfNumber);
        SetClass(await environment.AddBotAsync(names[BotBuild.WantedVariant(true)].First(), 20).ConfigureAwait(false), BotClassNumbers.FairyElfNumber);
        var healer = SetClass(await environment.AddBotAsync(names[BotBuild.WantedVariant(true)].Last(), 80).ConfigureAwait(false), BotClassNumbers.FairyElfNumber);

        var result = await BotTeamHandler.FormAsync(player, count).ConfigureAwait(false);

        Assert.That(result.Members, Has.Count.EqualTo(count));
        Assert.That(result.Members[0], Is.SameAs(healer));
    }

    /// <summary>
    /// Tests that the team has a bot of each class before a second build of the same class joins.
    /// </summary>
    [Test]
    public async ValueTask DifferentClassesComeBeforeDifferentBuildsAsync()
    {
        var (environment, _, player) = await CreateAsync(0, 200, 200).ConfigureAwait(false);
        SetClass(player, BotClassNumbers.DarkKnightNumber);
        SetClass(await environment.AddBotAsync("A", 200).ConfigureAwait(false), BotClassNumbers.DarkWizardNumber);
        SetClass(await environment.AddBotAsync("B", 200).ConfigureAwait(false), BotClassNumbers.SoulMasterNumber);
        SetClass(await environment.AddBotAsync("C", 200).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        SetClass(await environment.AddBotAsync("D", 200).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        SetClass(await environment.AddBotAsync("E", 185).ConfigureAwait(false), BotClassNumbers.SummonerNumber);
        SetClass(await environment.AddBotAsync("F", 180).ConfigureAwait(false), BotClassNumbers.DarkLordNumber);

        var result = await BotTeamHandler.FormAsync(player, 3).ConfigureAwait(false);

        Assert.That(
            result.Members.Select(bot => BotBuild.GetBuildKey(bot).Line),
            Is.EquivalentTo(new[] { BotClassNumbers.DarkWizardNumber, BotClassNumbers.SummonerNumber, BotClassNumbers.DarkLordNumber }));
    }

    /// <summary>
    /// Tests that an archer elf joins a team beside the elf who heals, like any other class.
    /// </summary>
    [Test]
    public async ValueTask ArcherComesBesideHealerAsync()
    {
        var (environment, _, player) = await CreateAsync(0, 200, 200).ConfigureAwait(false);
        SetClass(player, BotClassNumbers.DarkKnightNumber);
        var names = Enumerable.Range(0, 100).Select(i => $"Elf{i}").ToLookup(BotBuild.GetVariant);
        var healer = SetClass(await environment.AddBotAsync(names[BotBuild.WantedVariant(true)].First(), 200).ConfigureAwait(false), BotClassNumbers.FairyElfNumber);
        SetClass(await environment.AddBotAsync("Knight1", 200).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        SetClass(await environment.AddBotAsync("Knight2", 200).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        var archer = SetClass(await environment.AddBotAsync(names[BotBuild.WantedVariant(false)].First(), 185).ConfigureAwait(false), BotClassNumbers.FairyElfNumber);

        var result = await BotTeamHandler.FormAsync(player, 2).ConfigureAwait(false);

        Assert.That(result.Members, Is.EquivalentTo(new[] { healer, archer }));
    }

    /// <summary>
    /// Tests that not always the same classes come, when several have a similar level.
    /// </summary>
    [Test]
    public async ValueTask ClassesAreRandomAsync()
    {
        var (environment, _, player) = await CreateAsync(0, 200, 200).ConfigureAwait(false);
        SetClass(player, BotClassNumbers.DarkKnightNumber);
        SetClass(await environment.AddBotAsync("A", 200).ConfigureAwait(false), BotClassNumbers.DarkWizardNumber);
        SetClass(await environment.AddBotAsync("B", 195).ConfigureAwait(false), BotClassNumbers.DarkLordNumber);
        SetClass(await environment.AddBotAsync("C", 190).ConfigureAwait(false), BotClassNumbers.SummonerNumber);

        var seen = new HashSet<string>();
        for (var i = 0; i < 40; i++)
        {
            seen.Add((await BotTeamHandler.FormAsync(player, 1).ConfigureAwait(false)).Members.Single().Name);
            await BotTeamHandler.DismissAsync(player).ConfigureAwait(false);
        }

        Assert.That(seen, Has.Count.EqualTo(3));
    }

    /// <summary>
    /// Tests that a Magic Gladiator only comes when there is nobody else with a similar level.
    /// </summary>
    [Test]
    public async ValueTask MagicGladiatorComesLastAsync()
    {
        var (environment, _, player) = await CreateAsync(0, 200, 200).ConfigureAwait(false);
        SetClass(player, BotClassNumbers.DarkKnightNumber);
        var gladiator = SetClass(await environment.AddBotAsync("A", 200).ConfigureAwait(false), BotClassNumbers.MagicGladiatorNumber);
        SetClass(await environment.AddBotAsync("B", 190).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        SetClass(await environment.AddBotAsync("B2", 190).ConfigureAwait(false), BotClassNumbers.DarkKnightNumber);
        SetClass(await environment.AddBotAsync("C", 185).ConfigureAwait(false), BotClassNumbers.DarkLordNumber);

        var three = await BotTeamHandler.FormAsync(player, 3).ConfigureAwait(false);
        Assert.That(three.Members, Has.Count.EqualTo(3).And.Not.Contains(gladiator));
        var four = await BotTeamHandler.FormAsync(player, 4).ConfigureAwait(false);
        Assert.That(four.Members, Does.Contain(gladiator));
    }

    /// <summary>
    /// Tests that no wizard joins a team with a Magic Gladiator who fights like one, as long as there are others.
    /// </summary>
    [Test]
    public async ValueTask EnergyGladiatorCountsAsWizardAsync()
    {
        var (environment, _, player) = await CreateAsync(0, 200, 200).ConfigureAwait(false);
        SetClass(player, BotClassNumbers.DarkKnightNumber);
        var gladiatorName = Enumerable.Range(0, 100).Select(i => $"Gladiator{i}").First(name => BotBuild.GetVariant(name) == 1);
        SetClass(await environment.AddBotAsync(gladiatorName, 200).ConfigureAwait(false), BotClassNumbers.MagicGladiatorNumber);
        await BotTeamHandler.FormAsync(player, 1).ConfigureAwait(false);
        SetClass(await environment.AddBotAsync("A", 200).ConfigureAwait(false), BotClassNumbers.DarkWizardNumber);
        var lord = SetClass(await environment.AddBotAsync("F", 180).ConfigureAwait(false), BotClassNumbers.DarkLordNumber);

        var two = await BotTeamHandler.FormAsync(player, 2).ConfigureAwait(false);

        Assert.That(two.Members, Has.Count.EqualTo(2).And.Contains(lord));
    }

    /// <summary>
    /// Tests that a weak player gets the bots with the most similar level.
    /// </summary>
    [Test]
    public async ValueTask WeakPlayerGetsWeakBotsAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(60, 1, 119).ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Hero", 20).ConfigureAwait(false);

        var result = await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false);

        Assert.That(result.Members, Has.Count.EqualTo(4));
        Assert.That(result.Members.Select(bot => bot.Level), Is.All.InRange(1, 39));
    }

    /// <summary>
    /// Tests that a new character gets other beginners, when there are enough of them, and not somebody who is ten
    /// levels ahead.
    /// </summary>
    [Test]
    public async ValueTask NewCharacterStartsWithBeginnersAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(48, 1, 48).ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Hero", 1).ConfigureAwait(false);

        var result = await BotTeamHandler.FormAsync(player, 3).ConfigureAwait(false);

        Assert.That(result.Members, Has.Count.EqualTo(3));
        Assert.That(result.Members.Where(bot => !BotBuild.IsSupportElf(bot)).Select(bot => bot.Level), Is.All.LessThan(8));
    }

    /// <summary>
    /// Tests that the bots follow at once to another map, no matter if they may go there, and stand close to
    /// the player.
    /// </summary>
    [Test]
    public async ValueTask TeamFollowsToAnyMapAsync()
    {
        var (environment, _, player) = await CreateAsync(10, 1, 20).ConfigureAwait(false);
        var team = (await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false)).Members;
        var otherMap = await environment.GetMapAsync(1).ConfigureAwait(false);
        var time = new TestTimeProvider();
        var navigators = team.Select(bot => (Bot: bot, Navigator: new BotNavigator(bot, time))).ToList();
        try
        {
            await FollowAsync().ConfigureAwait(false);
            await environment.MoveToMapAsync(player, otherMap).ConfigureAwait(false);
            await FollowAsync().ConfigureAwait(false);
            Assert.That(team.Select(bot => bot.CurrentMap), Is.All.SameAs(environment.Map), "The player may only pass the map.");

            time.Now += TimeSpan.FromSeconds(3);
            await FollowAsync().ConfigureAwait(false);

            Assert.That(team.Select(bot => bot.CurrentMap), Is.All.SameAs(otherMap));
            Assert.That(team.Select(bot => bot.GetDistanceTo(player.Position)), Is.All.LessThan(9));
        }
        finally
        {
            foreach (var (_, navigator) in navigators)
            {
                await navigator.DisposeAsync().ConfigureAwait(false);
            }
        }

        async ValueTask FollowAsync()
        {
            foreach (var (bot, navigator) in navigators)
            {
                Assert.That(await navigator.TryFollowTeamLeaderAsync(bot.CurrentMap!, false, false, CancellationToken.None).ConfigureAwait(false), Is.True);
            }
        }
    }

    /// <summary>
    /// Tests that a bot which is a few steps behind walks to the player.
    /// </summary>
    [Test]
    public async ValueTask TeamWalksWithThePlayerAsync()
    {
        var (environment, _, player) = await CreateAsync(1, 100, 100).ConfigureAwait(false);
        var bot = (await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false)).Members[0];
        await bot.MoveAsync(new Point(120, 100)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bot);

        await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);

        Assert.That(bot.IsWalking, Is.True);
        Assert.That(bot.WalkTarget.X, Is.LessThan(120));
    }

    /// <summary>
    /// Tests that the bots don't stand on the same spot as the player or another bot, but around the player.
    /// </summary>
    [Test]
    public async ValueTask TeamStandsAroundThePlayerAsync()
    {
        var (environment, _, player) = await CreateAsync(4, 200, 200).ConfigureAwait(false);
        var team = (await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false)).Members;
        Assert.That(team, Has.Count.EqualTo(4));

        var now = DateTimeOffset.UtcNow;
        var time = new Mock<TimeProvider>();
        time.Setup(provider => provider.GetUtcNow()).Returns(() => now);
        var places = new List<Point>();
        foreach (var bot in team)
        {
            await bot.MoveAsync(player.Position).ConfigureAwait(false);
            await using var navigator = new BotNavigator(bot, time.Object);
            await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);
            now += TimeSpan.FromMinutes(1);
            await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);
            Assert.That(bot.IsWalking, Is.True);
            places.Add(bot.WalkTarget);

            await bot.StopWalkingAsync().ConfigureAwait(false);
            await bot.MoveAsync(navigator.GetPlaceAroundLeader(environment.Map, player)).ConfigureAwait(false);
            await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);
            Assert.That(bot.IsWalking, Is.False, "It stays at its place.");
        }

        Assert.That(places, Is.Unique);
        Assert.That(places.Select(place => place.EuclideanDistanceTo(player.Position)), Is.All.InRange(3, 5));
    }

    /// <summary>
    /// Tests that two bots which fight the same target at close quarters don't walk to the same spot.
    /// </summary>
    [Test]
    public async ValueTask FightersStandNextToEachOtherAsync()
    {
        var (_, bots, player) = await CreateAsync(2, 200, 200).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.MoveAsync(new Point((byte)(player.Position.X + 5), player.Position.Y)).ConfigureAwait(false);
            bot.HuntingOrigin = player.Position;
            Assert.That(await new MovementHandler(bot, new BotMuHelperSettings()).MoveCloserToTargetAsync(player, 1).ConfigureAwait(false), Is.True);
        }

        Assert.That(bots[0].WalkTarget, Is.Not.EqualTo(bots[1].WalkTarget));
        Assert.That(bots.Select(bot => bot.WalkTarget.EuclideanDistanceTo(player.Position)), Is.All.InRange(1, 1.5));
    }

    /// <summary>
    /// Tests that the bot goes its own way when the player left the party.
    /// </summary>
    [Test]
    public async ValueTask TeamEndsWithThePartyAsync()
    {
        var (environment, _, player) = await CreateAsync(10, 100, 200).ConfigureAwait(false);
        var team = (await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false)).Members;

        await player.Party!.KickMySelfAsync(player).ConfigureAwait(false);
        foreach (var bot in team)
        {
            await using var navigator = new BotNavigator(bot);
            Assert.That(await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false), Is.False);
        }

        Assert.That(team.Select(bot => bot.IsTeamMember), Is.All.False);
        Assert.That(await BotTeamHandler.DismissAsync(player).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// Tests that the team may enter an event of any level together with the player, unlike other bots.
    /// </summary>
    /// <param name="minimumLevel">The minimum level of the event.</param>
    /// <param name="maximumLevel">The maximum level of the event.</param>
    /// <param name="requiresMasterClass">Whether the event is only for master classes.</param>
    [TestCase(281, 330, false, Description = "The bot is too weak")]
    [TestCase(15, 80, false, Description = "The bot is too strong")]
    [TestCase(15, 400, true, Description = "The bot is no master")]
    public async ValueTask TeamEntersEventsOfAnyLevelAsync(int minimumLevel, int maximumLevel, bool requiresMasterClass)
    {
        var (_, bots, player) = await CreateAsync(1, 100, 100).ConfigureAwait(false);
        var definition = new MiniGameDefinition { MinimumCharacterLevel = minimumLevel, MaximumCharacterLevel = maximumLevel, RequiresMasterClass = requiresMasterClass };
        Assert.That(BotMiniGameHandler.IsEligible(bots[0], definition, out _), Is.False);

        await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false);

        Assert.That(BotMiniGameHandler.IsEligible(bots[0], definition, out _), Is.True);
        Assert.That(BotMiniGameHandler.SnapshotPartyBots(player), Is.EqualTo(bots));
    }

    /// <summary>
    /// Tests the cases in which no team can be formed.
    /// </summary>
    [Test]
    public async ValueTask TeamIsRefusedAsync()
    {
        var (environment, bots, player) = await CreateAsync(2, 100, 100).ConfigureAwait(false);
        var other = await environment.AddHumanAsync("Other").ConfigureAwait(false);
        var party = environment.Context.PartyManager.CreateParty();
        await party.AddAsync(other).ConfigureAwait(false);
        await party.AddAsync(player).ConfigureAwait(false);
        await party.AddAsync(bots[0]).ConfigureAwait(false);

        Assert.That((await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false)).Status, Is.EqualTo(BotTeamStatus.PlayerIsNotPartyMaster));

        await party.KickMySelfAsync(player).ConfigureAwait(false);
        bots[1].IsAlive = false;
        Assert.That((await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false)).Status, Is.EqualTo(BotTeamStatus.NobodyIsFree), "One is in the party of somebody else, the other one is dead.");
        Assert.That(player.Party, Is.Null);

        player.IsAlive = false;
        Assert.That((await BotTeamHandler.FormAsync(player, null).ConfigureAwait(false)).Status, Is.EqualTo(BotTeamStatus.PlayerIsBusy));
    }

    private static async ValueTask<(BotGuildTestEnvironment Environment, List<OfflinePlayer> Bots, Player Player)> CreateAsync(int botCount, int minimumLevel, int maximumLevel)
    {
        var environment = BotGuildTestEnvironment.Create();
        environment.Context.Configuration.MaximumPartySize = 5;
        var bots = await environment.AddBotsAsync(botCount, minimumLevel, maximumLevel).ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Hero", 200).ConfigureAwait(false);
        return (environment, bots, player);
    }

    private static TPlayer SetClass<TPlayer>(TPlayer player, byte number)
        where TPlayer : Player
    {
        player.SelectedCharacter!.CharacterClass!.Number = number;
        return player;
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
