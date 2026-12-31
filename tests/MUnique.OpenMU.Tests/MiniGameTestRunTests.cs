// <copyright file="MiniGameTestRunTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.MiniGames;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.MiniGames;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.PlugIns.PeriodicTasks;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.GameServer.RemoteView.MuHelper;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Tests for the game master's private test runs of mini game events,
/// see <see cref="StartMiniGameTestRunAction"/> and <see cref="TestEventChatCommandPlugIn"/>.
/// </summary>
[TestFixture]
public class MiniGameTestRunTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly Point GuardPosition = new(38, 100);

    private readonly List<MiniGameContext> _gamesToDispose = new();

    /// <summary>
    /// Disposes the games, so that their background loops don't leak into other tests.
    /// </summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var game in this._gamesToDispose)
        {
            await game.DisposeAsync().ConfigureAwait(false);
        }

        this._gamesToDispose.Clear();
    }

    /// <summary>
    /// Tests the parsing of the delay argument: minutes by default or with 'm', seconds with 's'.
    /// </summary>
    /// <param name="value">The argument value.</param>
    /// <param name="expectedSeconds">The expected delay in seconds, or -1 if the value is invalid.</param>
    [TestCase(null, 120)]
    [TestCase("", 120)]
    [TestCase("2", 120)]
    [TestCase("5m", 300)]
    [TestCase("90s", 90)]
    [TestCase("60", 3600)]
    [TestCase("61", -1)]
    [TestCase("-1", -1)]
    [TestCase("soon", -1)]
    public void ParsesDelay(string? value, int expectedSeconds)
    {
        var valid = TestEventChatCommandPlugIn.TryParseDelay(value, out var delay);

        Assert.That(valid, Is.EqualTo(expectedSeconds >= 0));
        if (valid)
        {
            Assert.That(delay, Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));
        }
    }

    /// <summary>
    /// Tests that the entering phase ends one countdown before the requested start,
    /// and that both phases keep their minimum duration.
    /// </summary>
    /// <param name="requestedSeconds">The requested time until the start.</param>
    /// <param name="expectedEnterSeconds">The expected entering phase.</param>
    [TestCase(120, 90)]
    [TestCase(60, 30)]
    [TestCase(10, 30)]
    [TestCase(7200, 3570)]
    public void EnterDurationEndsOneCountdownBeforeTheStart(int requestedSeconds, int expectedEnterSeconds)
    {
        Assert.That(
            StartMiniGameTestRunAction.GetEnterDuration(TimeSpan.FromSeconds(requestedSeconds)),
            Is.EqualTo(TimeSpan.FromSeconds(expectedEnterSeconds)));
    }

    /// <summary>
    /// Tests that the level which matches the character is selected, that an explicit level
    /// overrides the level ranges, and that nothing is selected if no level matches.
    /// </summary>
    /// <param name="characterLevel">The character level.</param>
    /// <param name="requestedLevel">The requested event level, 0 for none.</param>
    /// <param name="expectedLevel">The expected event level, 0 for none.</param>
    [TestCase(100, 0, 1)]
    [TestCase(150, 0, 2)]
    [TestCase(150, 1, 1)]
    [TestCase(10, 0, 0)]
    [TestCase(150, 9, 0)]
    public async Task SelectsEventLevelAsync(int characterLevel, int requestedLevel, int expectedLevel)
    {
        var player = await CreateGameMasterAsync(characterLevel).ConfigureAwait(false);

        var definition = StartMiniGameTestRunAction.SelectDefinition(player, MiniGameType.DevilSquare, requestedLevel > 0 ? (byte)requestedLevel : null);

        Assert.That(definition?.GameLevel ?? 0, Is.EqualTo(expectedLevel));
    }

    /// <summary>
    /// Tests that an unknown event level is refused with a message which names the event.
    /// </summary>
    [Test]
    public async Task UnknownEventLevelIsRefusedAsync()
    {
        var player = await CreateGameMasterAsync(150).ConfigureAwait(false);

        var entered = await new StartMiniGameTestRunAction().TryStartAsync(player, MiniGameType.DevilSquare, 9, TimeSpan.FromMinutes(2)).ConfigureAwait(false);

        Assert.That(entered, Is.False);
        Assert.That(player.CurrentMiniGame, Is.Null);
        var messages = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        messages.Verify(m => m.ShowMessageAsync(It.Is<string>(text => text.Contains("Devil Square has no available level 9")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// Tests that the game master enters a private, unannounced test run of the matching
    /// level and is told its level range and start.
    /// </summary>
    [Test]
    public async Task GameMasterEntersPrivateTestRunAsync()
    {
        var player = await CreateGameMasterAsync(150).ConfigureAwait(false);
        var announcements = new RecordingPlugIn();
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameEntranceOpenedPlugIn>(announcements);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameStartedPlugIn>(announcements);

        var entered = await new StartMiniGameTestRunAction().TryStartAsync(player, MiniGameType.DevilSquare, null, TimeSpan.FromMinutes(2)).ConfigureAwait(false);

        Assert.That(entered, Is.True);
        var game = player.CurrentMiniGame!;
        this._gamesToDispose.Add(game);
        Assert.That(game, Is.InstanceOf<DevilSquareContext>());
        Assert.That(game.Definition, Is.InstanceOf<GameMasterTestRunDefinition>());
        Assert.That(game.Definition.GameLevel, Is.EqualTo(2));
        Assert.That(game.Definition.MapCreationPolicy, Is.EqualTo(MiniGameMapCreationPolicy.OnePerPlayer));
        Assert.That(game.EnterEndsAtUtc - DateTime.UtcNow, Is.InRange(TimeSpan.FromSeconds(80), TimeSpan.FromSeconds(90)));

        // Other players don't find the game: it's not the shared game of the level.
        var source = ((GameMasterTestRunDefinition)game.Definition).Source;
        Assert.That(player.GameContext.MiniGames.TryGetRunningMiniGame(source, null), Is.Null);

        // The test run doesn't count as a running event for the scheduled and forced starts.
        Assert.That(new DevilSquareStartPlugIn().IsEventActive(player.GameContext), Is.False);

        var messages = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        messages.Verify(m => m.ShowMessageAsync(It.Is<string>(text => text.Contains("131-180") && text.Contains("2:00")), MessageType.BlueNormal), Times.Once);

        // The client loads the event map, then the event starts with the game master alone.
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(game.Map));
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        Assert.That(announcements.Calls, Is.Empty);
    }

    /// <summary>
    /// Tests that a game master can't start a test run while being in an event.
    /// </summary>
    [Test]
    public async Task GameMasterInEventCantStartTestRunAsync()
    {
        var player = await CreateGameMasterAsync(150).ConfigureAwait(false);
        var action = new StartMiniGameTestRunAction();
        Assert.That(await action.TryStartAsync(player, MiniGameType.DevilSquare, null, TimeSpan.FromMinutes(2)).ConfigureAwait(false), Is.True);
        var game = player.CurrentMiniGame!;
        this._gamesToDispose.Add(game);

        Assert.That(await action.TryStartAsync(player, MiniGameType.DevilSquare, 1, TimeSpan.FromMinutes(2)).ConfigureAwait(false), Is.False);
        Assert.That(player.CurrentMiniGame, Is.SameAs(game));
    }

    /// <summary>
    /// Tests that a player enters a private event together with the team of bots at any time and without a
    /// ticket, no matter if their levels fit, and that the event starts with all of them.
    /// </summary>
    [Test]
    public async Task PlayerEntersPrivateEventWithTeamAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);

        var game = await this.EnterPrivateEventAsync(player, bots, "/ds").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(game.Definition.GameLevel, Is.EqualTo(2));
            Assert.That(game.EnterEndsAtUtc - DateTime.UtcNow, Is.InRange(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30)));
            Assert.That(bots.Select(bot => bot.CurrentMiniGame), Is.All.SameAs(game));
            Assert.That(bots.Select(bot => bot.CurrentMap), Is.All.SameAs(game.Map));
            Assert.That(bots.Select(bot => bot.Party), Is.All.SameAs(player.Party));
        });
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        Assert.That(game.PlayerCount, Is.EqualTo(4));
    }

    /// <summary>
    /// Tests that the player can choose another level of the event.
    /// </summary>
    [Test]
    public async Task PlayerChoosesLevelOfPrivateEventAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);

        var game = await this.EnterPrivateEventAsync(player, bots, "/ds 1").ConfigureAwait(false);

        Assert.That(game.Definition.GameLevel, Is.EqualTo(1));
    }

    /// <summary>
    /// Tests that a player is told how to choose the level when none matches, and that a dead player
    /// can't enter.
    /// </summary>
    [Test]
    public async Task PrivateEventIsRefusedAsync()
    {
        var (player, _) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        var messages = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        var command = new DevilSquareChatCommandPlugIn();

        player.Attributes![Stats.Level] = 5;
        await command.HandleCommandAsync(player, "/ds").ConfigureAwait(false);
        messages.Verify(m => m.ShowMessageAsync(It.Is<string>(text => text.StartsWith("No level of Devil Square ") && text.Contains("/ds 1")), MessageType.BlueNormal), Times.Once);

        player.IsAlive = false;
        await command.HandleCommandAsync(player, "/ds 1").ConfigureAwait(false);
        Assert.That(player.CurrentMiniGame, Is.Null);
    }

    /// <summary>
    /// Tests that the team follows the player out of the event, so that the event ends and the player can
    /// enter again.
    /// </summary>
    [Test]
    public async Task TeamLeavesEventWithPlayerAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        var outside = player.CurrentMap!;
        var game = await this.EnterPrivateEventAsync(player, bots, "/ds").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        var time = new TestTimeProvider();
        await using var first = new BotNavigator(bots[0], time);
        await using var second = new BotNavigator(bots[1], time);
        await using var third = new BotNavigator(bots[2], time);
        BotNavigator[] navigators = [first, second, third];
        Assert.That(await first.TryLeaveEventWithTeamLeaderAsync().ConfigureAwait(false), Is.False, "The player is still there.");

        await player.WarpToAsync(new ExitGate { Map = outside.Definition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 }).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        foreach (var navigator in navigators)
        {
            Assert.That(await navigator.TryLeaveEventWithTeamLeaderAsync().ConfigureAwait(false), Is.False);
        }

        time.Now += TimeSpan.FromSeconds(3);
        foreach (var navigator in navigators)
        {
            Assert.That(await navigator.TryLeaveEventWithTeamLeaderAsync().ConfigureAwait(false), Is.True);
        }

        Assert.Multiple(() =>
        {
            Assert.That(bots.Select(bot => bot.CurrentMiniGame), Is.All.Null);
            Assert.That(bots.Select(bot => bot.CurrentMap), Is.All.SameAs(outside));
            Assert.That(game.PlayerCount, Is.Zero);
        });
    }

    /// <summary>
    /// Tests that the bots attack the gate of the castle when there are no monsters around.
    /// </summary>
    [Test]
    public async Task TeamDestroysObstaclesOfEventAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        var game = await this.EnterPrivateEventAsync(player, bots, "/ds").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        var bot = bots[2];
        bot.HuntingOrigin = bot.Position;
        bot.Attributes!.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        bot.Attributes.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        bot.Attributes.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.AttackRatePvm);
        var gate = await AddGateAsync(game, bot, new Point((byte)(bot.Position.X + 1), bot.Position.Y)).ConfigureAwait(false);
        var settings = new MuHelperSettings { HuntingRange = 6, FallbackBasicAttack = true };
        var combat = new CombatHandler(bot, settings, new MovementHandler(bot, settings));

        var deadline = DateTime.UtcNow.Add(Timeout);
        while (gate.Health >= 1000 && DateTime.UtcNow < deadline)
        {
            await combat.PerformAttackAsync().ConfigureAwait(false);
            await Task.Delay(50).ConfigureAwait(false);
        }

        Assert.That(gate.Health, Is.LessThan(1000));
    }

    /// <summary>
    /// Tests that the bots move forward together with the player, even when there is still something to
    /// attack within the range of their own place. Otherwise they would stay at the entrance.
    /// </summary>
    [Test]
    public async Task TeamAdvancesWithPlayerInEventAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        var game = await this.EnterPrivateEventAsync(player, bots, "/ds").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        var bot = bots[2];
        await bot.MoveAsync(new Point(100, 100)).ConfigureAwait(false);
        await player.MoveAsync(new Point(108, 100)).ConfigureAwait(false);
        await AddGateAsync(game, bot, new Point(104, 104)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bot);

        var deadline = DateTime.UtcNow.Add(Timeout);
        while ((bot.IsWalking || bot.GetDistanceTo(player.Position) > 5) && DateTime.UtcNow < deadline)
        {
            Assert.That(await navigator.TryAdvanceWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.True);
            await Task.Delay(50).ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(bot.GetDistanceTo(player.Position), Is.LessThanOrEqualTo(5));
            Assert.That(bot.HuntingOrigin, Is.EqualTo(player.Position), "The bot fights what is around the player.");
        });
    }

    /// <summary>
    /// Tests that a bot which fights at close quarters isn't pulled back to the player, and that a bot
    /// which doesn't belong to the team takes part in the event on its own.
    /// </summary>
    [Test]
    public async Task TeamMemberStaysAtItsOpponentInEventAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        var game = await this.EnterPrivateEventAsync(player, bots, "/ds").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        var bot = bots[2];
        await bot.MoveAsync(new Point(100, 100)).ConfigureAwait(false);
        await player.MoveAsync(new Point(106, 100)).ConfigureAwait(false);
        await AddGateAsync(game, bot, new Point(101, 100)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bot);

        Assert.That(await navigator.TryAdvanceWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(bot.IsWalking, Is.False);
            Assert.That(bot.Position, Is.EqualTo(new Point(100, 100)));
        });

        bot.IsTeamMember = false;
        Assert.That(await navigator.TryAdvanceWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// Tests that the bots run ahead of the player to the gate of the Blood Castle, but not further than the
    /// player can see them, and that they catch up when the player is ahead.
    /// </summary>
    /// <param name="botX">The x-coordinate of the bot.</param>
    /// <param name="playerX">The x-coordinate of the player.</param>
    /// <param name="gateX">The x-coordinate of the gate.</param>
    /// <param name="expectedMinimumX">The minimum x-coordinate which the bot reaches.</param>
    /// <param name="expectedMaximumX">The maximum x-coordinate which the bot reaches.</param>
    [TestCase(100, 100, 110, 107, 110, TestName = "The team runs to the gate")]
    [TestCase(100, 100, 150, 114, 120, TestName = "The team waits for the player")]
    [TestCase(100, 112, 114, 111, 114, TestName = "The team catches up with the player")]
    public async Task TeamChargesThroughCastleAsync(byte botX, byte playerX, byte gateX, int expectedMinimumX, int expectedMaximumX)
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        var game = await this.EnterPrivateEventAsync(player, bots, "/ds").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        var bot = bots[2];
        await bot.MoveAsync(new Point(botX, 100)).ConfigureAwait(false);
        await player.MoveAsync(new Point(playerX, 100)).ConfigureAwait(false);
        await AddGateAsync(game, bot, new Point(gateX, 100)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bot);
        Assert.That(await navigator.TryChargeWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.False, "It's not the Blood Castle.");

        game.Definition.Type = MiniGameType.BloodCastle;
        // It counts the checks and not the time, because a busy computer can take longer than that for a single one.
        const int checksUntilArrived = 10;
        var deadline = DateTime.UtcNow.Add(Timeout);
        for (var idleChecks = 0; idleChecks < checksUntilArrived && DateTime.UtcNow < deadline;)
        {
            Assert.That(await navigator.TryChargeWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.True);
            idleChecks = bot.IsWalking ? 0 : idleChecks + 1;
            await Task.Delay(50).ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(bot.IsWalking, Is.False);
            Assert.That((int)bot.Position.X, Is.InRange(expectedMinimumX, expectedMaximumX));
        });
    }

    /// <summary>
    /// Tests that the bots follow the player again when there is nothing left to charge at, e.g. on the way
    /// back with the weapon of the archangel.
    /// </summary>
    [Test]
    public async Task TeamDoesntChargeWithoutObjectiveAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        var game = await this.EnterPrivateEventAsync(player, bots, "/ds").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        game.Definition.Type = MiniGameType.BloodCastle;
        await using var navigator = new BotNavigator(bots[2]);

        Assert.Multiple(async () =>
        {
            Assert.That(await navigator.TryChargeWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.False);
            Assert.That(await navigator.TryAdvanceWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.True);
        });
    }

    /// <summary>
    /// Tests that the team stays together in a private Chaos Castle: nobody of it can hurt the player, but it
    /// supports the player with its buffs. In the original event, the party is split up.
    /// </summary>
    [Test]
    public async Task TeamStaysTogetherInChaosCastleAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        AddChaosCastle(player);

        var game = await this.EnterPrivateEventAsync(player, bots, "/cc").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);

        var buff = new Persistence.BasicModel.Skill { SkillType = SkillType.Buff };
        Assert.Multiple(() =>
        {
            Assert.That(game, Is.InstanceOf<ChaosCastleContext>());
            Assert.That(bots.Select(bot => bot.CurrentMiniGame), Is.All.SameAs(game));
            Assert.That(bots.Select(bot => bot.Party), Is.All.Not.Null.And.All.SameAs(player.Party));
            Assert.That(bots.Any(bot => BotPvpRules.IsLegalPvpTarget(bot, player)), Is.False);
            Assert.That(BotPvpRules.IsLegalPvpTarget(bots[0], bots[1]), Is.False);
            Assert.That(game.IsSkillAllowed(buff, bots[0], player), Is.True);
        });

        // Whoever leaves the party is an opponent, like in the original event.
        await bots[0].Party!.KickMySelfAsync(bots[0]).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(BotPvpRules.IsLegalPvpTarget(bots[0], player), Is.True);
            Assert.That(game.IsSkillAllowed(buff, bots[0], player), Is.False);
        });
    }

    /// <summary>
    /// Tests that the test run of a game master splits the party up, like the original event.
    /// </summary>
    [Test]
    public async Task TestRunOfChaosCastleSplitsPartyAsync()
    {
        var (player, _) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        AddChaosCastle(player);

        await new StartMiniGameTestRunAction().TryStartAsync(player, MiniGameType.ChaosCastle, null, TimeSpan.FromMinutes(2)).ConfigureAwait(false);

        this._gamesToDispose.Add(player.CurrentMiniGame!);
        Assert.That(player.Party, Is.Null);
    }

    /// <summary>
    /// Tests that the event is won as soon as only the own team is left, and that the player is the winner
    /// even when a bot of the team has the better score.
    /// </summary>
    [Test]
    public async Task ChaosCastleIsWonByTeamAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        AddChaosCastle(player);
        var game = await this.EnterPrivateEventAsync(player, bots, "/cc").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        var guard = await WaitForAsync(() => game.Map.GetAttackablesInRange(GuardPosition, 1).OfType<Monster>().FirstOrDefault()).ConfigureAwait(false);
        Assert.That(guard, Is.Not.Null);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing), "The event goes on while there is an opponent.");

        await guard!.ApplyDamageAsync(bots[1], 10000).ConfigureAwait(false);

        var scoreTable = Mock.Get(player.ViewPlugIns.GetPlugIn<IChaosCastleScoreTableViewPlugin>()!);
        await WaitForAsync(() => scoreTable.Invocations.Count > 0 ? scoreTable : null).ConfigureAwait(false);
        Assert.That(guard.IsAlive, Is.False);
        scoreTable.Verify(view => view.ShowScoreTableAsync(true, "Hero", It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()), Times.Once);
    }

    /// <summary>
    /// Tests that a bot goes toward the middle before the ground below it disappears, and when the explosion of a
    /// guard nearby could push it over the edge. Otherwise, it stays where it is.
    /// </summary>
    /// <param name="kills">The number of kills after which the ground disappears.</param>
    /// <param name="x">The x-coordinate of the bot.</param>
    /// <param name="y">The y-coordinate of the bot.</param>
    /// <param name="expectedX">The expected x-coordinate of the safe place, or 0 when the bot can stay.</param>
    /// <param name="expectedY">The expected y-coordinate of the safe place.</param>
    [TestCase(10, 24, 80, 26, 82, TestName = "Bot leaves the corner which falls")]
    [TestCase(10, 34, 77, 33, 78, TestName = "Bot leaves the side which falls")]
    [TestCase(10, 34, 90, 0, 0, TestName = "Bot stays on the remaining ground")]
    [TestCase(60, 24, 80, 0, 0, TestName = "Bot stays at the edge without a guard nearby")]
    [TestCase(60, 43, 100, 40, 97, TestName = "Bot leaves the edge with a guard nearby")]
    [TestCase(60, 40, 100, 0, 0, TestName = "Bot stays with a guard while the edge is far")]
    [TestCase(10, 40, 100, 37, 97, TestName = "Bot leaves the ground which becomes the edge")]
    public async Task BotLeavesFallingGroundAsync(short kills, byte x, byte y, byte expectedX, byte expectedY)
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        AddChaosCastle(player, kills);
        var game = await this.EnterPrivateEventAsync(player, bots, "/cc").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);

        Assert.That(game.GetRefuge(new Point(x, y)), Is.EqualTo(expectedX == 0 ? (Point?)null : new Point(expectedX, expectedY)));
        if (expectedX > 0)
        {
            var bot = bots[2];
            await bot.MoveAsync(new Point(x, y)).ConfigureAwait(false);
            await using var navigator = new BotNavigator(bot);
            while (await navigator.TryRetreatFromFallingGroundAsync(game.Map, default).ConfigureAwait(false))
            {
                Assert.That(await WaitForAsync(() => bot.IsWalking ? null : bot).ConfigureAwait(false), Is.Not.Null);
            }

            Assert.That(bot.Position, Is.EqualTo(new Point(expectedX, expectedY)));
        }
    }

    /// <summary>
    /// Tests that the bots look for the remaining guards, when there are none around the player. The guards only
    /// come when they see somebody, so nothing would happen until the time is up.
    /// </summary>
    [Test]
    public async Task BotLooksForRemainingGuardAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        AddChaosCastle(player);
        var game = await this.EnterPrivateEventAsync(player, bots, "/cc").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        await WaitForAsync(() => game.Map.GetAttackablesInRange(GuardPosition, 1).OfType<Monster>().FirstOrDefault()).ConfigureAwait(false);
        var bot = bots[2];
        var start = new Point(30, 80);
        await player.MoveAsync(start).ConfigureAwait(false);
        await bot.MoveAsync(start).ConfigureAwait(false);

        await using var navigator = new BotNavigator(bot);
        for (var i = 0; i < 20; i++)
        {
            Assert.That(await navigator.TryAdvanceWithTeamLeaderAsync(game.Map, default).ConfigureAwait(false), Is.True);
            await WaitForAsync(() => bot.IsWalking ? null : bot).ConfigureAwait(false);
        }

        Assert.That(bot.GetDistanceTo(GuardPosition), Is.LessThanOrEqualTo(6));
        Assert.That(bot.HuntingOrigin, Is.EqualTo(bot.Position), "The bot fights the guard, not what is around the player.");
    }

    /// <summary>
    /// Tests that guards which die at the same time don't push a player further than a single one. Otherwise,
    /// an area skill would throw the own team down from the middle of the arena.
    /// </summary>
    [Test]
    public async Task ExplosionsPushOnlyOnceAsync()
    {
        var (player, bots) = await CreatePlayerWithTeamAsync().ConfigureAwait(false);
        AddChaosCastle(player, guards: 5);
        player.GameContext.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ChaosCastleExplosionFeaturePlugIn>();
        player.GameContext.PlugInManager.ActivatePlugIn<ChaosCastleExplosionFeaturePlugIn>();
        var explosions = player.GameContext.FeaturePlugIns.GetPlugIn<ChaosCastleExplosionFeaturePlugIn>()!;
        explosions.Configuration = new ChaosCastleExplosionConfiguration { ExplosionChancePercent = 100 };
        var game = await this.EnterPrivateEventAsync(player, bots, "/cc").ConfigureAwait(false);
        await SkipUntilPlayingAsync(game).ConfigureAwait(false);
        var guards = await WaitForAsync(() => game.Map.GetAttackablesInRange(GuardPosition, 1).OfType<Monster>().ToList() is { Count: 5 } list ? list : null).ConfigureAwait(false);
        Assert.That(guards, Is.Not.Null);
        await player.MoveAsync(GuardPosition).ConfigureAwait(false);

        foreach (var guard in guards!)
        {
            await guard.ApplyDamageAsync(bots[1], 10000).ConfigureAwait(false);
        }

        await WaitForAsync(() => player.Position == GuardPosition ? null : player).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Position, Is.Not.EqualTo(GuardPosition));
            Assert.That(Math.Abs(player.Position.X - GuardPosition.X), Is.LessThanOrEqualTo(4));
            Assert.That(Math.Abs(player.Position.Y - GuardPosition.Y), Is.LessThanOrEqualTo(4));
        });
    }

    private static async Task<T?> WaitForAsync<T>(Func<T?> getValue)
        where T : class
    {
        var deadline = DateTime.UtcNow.Add(Timeout);
        T? value;
        while ((value = getValue()) is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }

        return value;
    }

    /// <summary>
    /// Adds the Chaos Castle with its two pits, with guards at one place, and with an outer ring which disappears.
    /// </summary>
    private static void AddChaosCastle(Player player, short killsUntilGroundFalls = 60, int guards = 1)
    {
        player.GameContext.PlugInManager.RegisterPlugIn<IMiniGameContextFactoryPlugIn, ChaosCastleContextFactoryPlugIn>();
        var configuration = player.GameContext.Configuration;
        var terrain = new byte[(256 * 256) + 3];
        for (var y = 0; y <= byte.MaxValue; y++)
        {
            for (var x = 0; x <= byte.MaxValue; x++)
            {
                var isArena = x is >= 23 and <= 44 && y is >= 75 and <= 108;
                var isPit = x is >= 32 and <= 35 && y is (>= 84 and <= 87) or (>= 96 and <= 99);
                terrain[3 + (y * 256) + x] = isArena && !isPit ? (byte)0 : (byte)TerrainAttributeType.NoGround;
            }
        }

        var map = new Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 18, IsActive = true, TerrainData = terrain };
        var guard = new Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 162, ObjectKind = NpcObjectKind.Monster, AttackDelay = TimeSpan.FromHours(1), MoveDelay = TimeSpan.FromHours(1) };
        guard.Attributes.Add(new Persistence.BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        guard.Attributes.Add(new Persistence.BasicModel.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 100 });
        for (var i = 0; i < guards; i++)
        {
            map.MonsterSpawns.Add(new Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = guard, GameMap = map, X1 = GuardPosition.X, X2 = GuardPosition.X, Y1 = GuardPosition.Y, Y2 = GuardPosition.Y, Quantity = 1, SpawnTrigger = SpawnTrigger.ManuallyForEvent });
        }

        configuration.Maps.Add(map);

        var definition = CreateDefinition(map, 1, 15, 200);
        definition.Name = "Chaos Castle 1";
        definition.Type = MiniGameType.ChaosCastle;
        definition.AllowParty = false;
        definition.Entrance!.X1 = definition.Entrance.X2 = 33;
        definition.Entrance.Y1 = definition.Entrance.Y2 = 91;
        var falling = new Persistence.BasicModel.MiniGameChangeEvent { Index = 1, Target = KillTarget.AnyObject, NumberOfKills = killsUntilGroundFalls };
        foreach (var (startX, startY, endX, endY) in new (byte, byte, byte, byte)[] { (23, 75, 44, 77), (23, 106, 44, 108), (23, 78, 25, 105), (42, 78, 44, 105) })
        {
            falling.TerrainChanges.Add(new Persistence.BasicModel.MiniGameTerrainChange { TerrainAttribute = TerrainAttributeType.NoGround, SetTerrainAttribute = true, StartX = startX, StartY = startY, EndX = endX, EndY = endY });
        }

        definition.ChangeEvents.Add(falling);
        configuration.MiniGameDefinitions.Add(definition);
    }

    private static async ValueTask<Destructible> AddGateAsync(MiniGameContext game, Player player, Point position)
    {
        var gateDefinition = new Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 131, ObjectKind = NpcObjectKind.Destructible };
        gateDefinition.Attributes.Add(new Persistence.BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        var place = new Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = gateDefinition, GameMap = game.Map.Definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y, Quantity = 1 };
        var gate = new Destructible(place, gateDefinition, game.Map, null, NullDropGenerator.Instance, player.GameContext.PlugInManager);
        gate.Initialize();
        await game.Map.AddAsync(gate).ConfigureAwait(false);
        return gate;
    }

    private static async ValueTask<Player> CreateGameMasterAsync(int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.PlugInManager.RegisterPlugIn<IMiniGameContextFactoryPlugIn, DevilSquareContextFactoryPlugIn>();
        player.Attributes![Stats.Level] = level;
        player.SelectedCharacter!.Name = "GameMaster";
        player.IsAlive = true;
        var configuration = player.GameContext.Configuration;
        var map = new Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 9, IsActive = true, TerrainData = new byte[(256 * 256) + 3] };
        configuration.Maps.Add(map);
        var definitions = new List<MiniGameDefinition>
        {
            CreateDefinition(map, 1, 15, 130),
            CreateDefinition(map, 2, 131, 180),
        };
        Mock.Get(configuration).Setup(c => c.MiniGameDefinitions).Returns(definitions);
        return player;
    }

    /// <summary>
    /// Creates a player of level 150 with three bots of other levels in the party.
    /// </summary>
    private static async ValueTask<(Player Player, List<OfflinePlayer> Bots)> CreatePlayerWithTeamAsync()
    {
        var player = await CreateGameMasterAsync(150).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Hero";
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        var party = new PartyManager(5, NullLogger<Party>.Instance).CreateParty();
        await party.AddAsync(player).ConfigureAwait(false);
        var bots = new List<OfflinePlayer>();
        foreach (var level in new[] { 50, 150, 300 })
        {
            var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(player.GameContext).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            bot.SelectedCharacter!.Name = $"Bot{level}";
            bot.Attributes![Stats.Level] = level;
            bot.Account!.IsBot = true;
            bot.IsAlive = true;
            bot.IsTeamMember = true;
            await party.AddAsync(bot).ConfigureAwait(false);
            bots.Add(bot);
        }

        return (player, bots);
    }

    private static MiniGameDefinition CreateDefinition(GameMapDefinition map, byte level, int minimumLevel, int maximumLevel)
    {
        var definitionMock = new Mock<MiniGameDefinition>();
        definitionMock.SetupGet(d => d.Rewards).Returns(new List<MiniGameReward>());
        definitionMock.SetupGet(d => d.SpawnWaves).Returns(new List<MiniGameSpawnWave>());
        definitionMock.SetupGet(d => d.ChangeEvents).Returns(new List<MiniGameChangeEvent>());
        definitionMock.SetupGet(d => d.Entrance).Returns(new ExitGate { Map = map });
        var definition = definitionMock.Object;
        definition.Name = $"Devil Square {level}";
        definition.Type = MiniGameType.DevilSquare;
        definition.GameLevel = level;
        definition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        definition.EnterDuration = TimeSpan.FromMinutes(5);
        definition.GameDuration = TimeSpan.FromMinutes(5);
        definition.ExitDuration = TimeSpan.FromMinutes(1);
        definition.MaximumPlayerCount = 10;
        definition.MinimumPlayerCount = 2;
        definition.AllowParty = true;
        definition.MinimumCharacterLevel = minimumLevel;
        definition.MaximumCharacterLevel = maximumLevel;
        definition.MinimumSpecialCharacterLevel = minimumLevel;
        definition.MaximumSpecialCharacterLevel = maximumLevel;
        return definition;
    }

    private static async Task SkipUntilPlayingAsync(MiniGameContext game)
    {
        var deadline = DateTime.UtcNow.Add(Timeout);
        while (game.State != MiniGameState.Playing && DateTime.UtcNow < deadline)
        {
            game.SkipCurrentWait();
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
    }

    private async ValueTask<MiniGameContext> EnterPrivateEventAsync(Player player, IEnumerable<OfflinePlayer> bots, string command)
    {
        PrivateEventChatCommandPlugInBase plugIn = command.StartsWith("/cc", StringComparison.Ordinal) ? new ChaosCastleChatCommandPlugIn() : new DevilSquareChatCommandPlugIn();
        await plugIn.HandleCommandAsync(player, command).ConfigureAwait(false);
        var game = player.CurrentMiniGame!;
        this._gamesToDispose.Add(game);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        }

        return game;
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    /// <summary>
    /// Records the announcements of mini games.
    /// </summary>
    [Guid("5D8E7C11-2B9A-4F0E-8C34-9A1F6B2E7D05")]
    private sealed class RecordingPlugIn : IMiniGameEntranceOpenedPlugIn, IMiniGameStartedPlugIn
    {
        public List<string> Calls { get; } = new();

        public ValueTask MiniGameEntranceOpenedAsync(MiniGameContext miniGame)
        {
            this.Calls.Add($"Opened {miniGame.Definition.GameLevel}");
            return ValueTask.CompletedTask;
        }

        public ValueTask MiniGameStartedAsync(MiniGameContext miniGame, IReadOnlyCollection<Player> players)
        {
            this.Calls.Add($"Started {miniGame.Definition.GameLevel} with {players.Count}");
            return ValueTask.CompletedTask;
        }
    }
}
