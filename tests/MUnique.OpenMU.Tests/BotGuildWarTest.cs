// <copyright file="BotGuildWarTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Moq;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Tests for the guild wars between a player and the bots.
/// </summary>
[TestFixture]
internal class BotGuildWarTest
{
    /// <summary>
    /// Tests that a war with one guild of the enemy camp pulls in the bots of both alliances, in equal numbers.
    /// </summary>
    [Test]
    public async ValueTask WarPullsInBothAlliancesAsync()
    {
        var (environment, bots, player) = await CreateAsync(100).ConfigureAwait(false);

        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[1]).ConfigureAwait(false);

        var playerSide = bots.Where(bot => ReferenceEquals(bot.GuildWarContext, player.GuildWarContext)).ToList();
        var botSide = bots.Where(bot => bot.IsGuildWarEnemy(player)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(player.GuildWarContext?.State, Is.EqualTo(GuildWarState.Started));
            Assert.That(playerSide, Has.Count.EqualTo(49));
            Assert.That(botSide, Has.Count.EqualTo(50));
            Assert.That(playerSide.Select(environment.Camps.GetCamp), Is.All.EqualTo(BotCamp.Ally));
            Assert.That(botSide.Select(environment.Camps.GetCamp), Is.All.EqualTo(BotCamp.Enemy));
            Assert.That(playerSide.Concat(botSide).Select(bot => bot.Battle), Is.All.Not.Null);
            Assert.That(player.GuildWarContext?.Score.MaximumScore, Is.EqualTo(200));
        });
    }

    /// <summary>
    /// Tests that a player without allies meets the configured least number of opponents, and that such
    /// a small war needs the usual 20 points.
    /// </summary>
    [Test]
    public async ValueTask PlayerWithoutAlliesMeetsFewOpponentsAsync()
    {
        var (environment, bots, player) = await CreateAsync(40, new BotGuildConfiguration { JoinPlayerAlliance = false }).ConfigureAwait(false);

        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(bots.Count(bot => bot.IsGuildWarEnemy(player)), Is.EqualTo(2));
            Assert.That(bots.Count(bot => ReferenceEquals(bot.GuildWarContext, player.GuildWarContext)), Is.Zero);
            Assert.That(player.GuildWarContext?.Score.MaximumScore, Is.EqualTo(20));
        });
    }

    /// <summary>
    /// Tests that the command without the name of a guild asks the leader of the enemy camp, and that a player who is
    /// no guild master takes over the ally guild before.
    /// </summary>
    /// <param name="isGuildMaster">Whether the player is a guild master already.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask CommandWithoutNameAsksTheEnemyCampAsync(bool isGuildMaster)
    {
        var environment = BotGuildTestEnvironment.Create();
        await environment.AddBotsAsync(40, 100, 300).ConfigureAwait(false);
        var player = isGuildMaster
            ? await environment.AddHumanGuildMasterAsync("Hero", "Heroes").ConfigureAwait(false)
            : await environment.AddHumanAsync("Hero").ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        var guildId = player.GuildStatus?.GuildId;

        await new GuildWarChatCommandPlugIn().HandleCommandAsync(player, "/war").ConfigureAwait(false);

        var opponent = environment.Camps.GetGuilds(BotCamp.Enemy).Single(guild => guild.Id == environment.Camps.EnemyLeaderGuildId);
        var botMaster = await environment.GetMasterAsync(opponent).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.GuildStatus?.Position, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(player.GuildWarContext?.State, Is.EqualTo(GuildWarState.Requested));
            Assert.That(player.GuildWarContext?.EnemyTeamName, Is.EqualTo(opponent.Name));
            Assert.That(botMaster.GuildWarContext?.State, Is.EqualTo(GuildWarState.Requested));
        });
        if (isGuildMaster)
        {
            Assert.That(player.GuildStatus?.GuildId, Is.EqualTo(guildId));
        }
    }

    /// <summary>
    /// Tests that the bot takes some seconds to answer.
    /// </summary>
    [Test]
    public async ValueTask AnswerTakesSomeSecondsAsync()
    {
        var (environment, _, player) = await CreateAsync(20).ConfigureAwait(false);
        var guild = environment.Camps.GetGuilds(BotCamp.Enemy)[0];
        var botMaster = await environment.GetMasterAsync(guild).ConfigureAwait(false);

        await new GuildWarRequestAction().RequestWarAsync(player, guild.Name).ConfigureAwait(false);
        await BotGuildAnswerHandler.ProcessAsync(botMaster).ConfigureAwait(false);

        Assert.That(botMaster.GuildWarContext?.State, Is.EqualTo(GuildWarState.Requested));
    }

    /// <summary>
    /// Tests that a war is declined when the bots don't accept wars, and that both can be asked again.
    /// </summary>
    [Test]
    public async ValueTask WarIsDeclinedWhenSwitchedOffAsync()
    {
        var (environment, _, player) = await CreateAsync(20, new BotGuildConfiguration { AcceptWars = false }).ConfigureAwait(false);

        var botMaster = await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);

        Assert.That(player.GuildWarContext, Is.Null);
        Assert.That(botMaster.GuildWarContext, Is.Null);
    }

    /// <summary>
    /// Tests that an allied guild declines a war against its own ally.
    /// </summary>
    [Test]
    public async ValueTask AlliedGuildDeclinesWarAsync()
    {
        var (environment, _, player) = await CreateAsync(20).ConfigureAwait(false);

        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Ally)[0]).ConfigureAwait(false);

        Assert.That(player.GuildWarContext, Is.Null);
    }

    /// <summary>
    /// Tests that a bot isn't called into the war against the player in whose party it hunts, and that
    /// bots leave a party of bots for the war.
    /// </summary>
    [Test]
    public async ValueTask CompanionOfThePlayerStaysOutOfTheWarAsync()
    {
        var (environment, bots, player) = await CreateAsync(20).ConfigureAwait(false);
        var guild = environment.Camps.GetGuilds(BotCamp.Enemy)[0];
        var enemies = bots.Where(bot => environment.Camps.GetCamp(bot) == BotCamp.Enemy && bot.Name != guild.MasterName).ToList();
        var party = environment.Context.PartyManager.CreateParty();
        await party.AddAsync(player).ConfigureAwait(false);
        await party.AddAsync(enemies[0]).ConfigureAwait(false);
        var botParty = environment.Context.PartyManager.CreateParty();
        await botParty.AddAsync(enemies[1]).ConfigureAwait(false);
        await botParty.AddAsync(enemies[2]).ConfigureAwait(false);

        await environment.RequestWarAsync(player, guild).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(enemies[0].GuildWarContext, Is.Null);
            Assert.That(enemies[0].Party, Is.SameAs(party));
            Assert.That(enemies[1].IsGuildWarEnemy(player), Is.True);
            Assert.That(enemies[1].Party, Is.Null);
        });
    }

    /// <summary>
    /// Tests that another bot takes the place of a fighter who leaves the game.
    /// </summary>
    [Test]
    public async ValueTask MissingFightersAreReplacedAsync()
    {
        var configuration = new BotGuildConfiguration { MaximumWarFighters = 5 };
        var (environment, bots, player) = await CreateAsync(40, configuration).ConfigureAwait(false);
        var botMaster = await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        var missing = bots.First(bot => bot.IsGuildWarEnemy(player) && !ReferenceEquals(bot, botMaster));

        await missing.DisconnectAsync().ConfigureAwait(false);
        await environment.UpdateWarsAsync(DateTime.UtcNow).ConfigureAwait(false);

        var active = bots.Where(bot => !ReferenceEquals(bot, missing)).ToList();
        Assert.That(active.Count(bot => bot.IsGuildWarEnemy(player)), Is.EqualTo(5));
        Assert.That(active.Count(bot => ReferenceEquals(bot.GuildWarContext, player.GuildWarContext)), Is.EqualTo(4));
    }

    /// <summary>
    /// Tests that the war is cancelled when the player leaves the game, and that all bots are free again.
    /// </summary>
    [Test]
    public async ValueTask WarIsCancelledWhenThePlayerLeavesAsync()
    {
        var (environment, bots, player) = await CreateAsync(40).ConfigureAwait(false);
        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        var score = player.GuildWarContext!.Score;

        await player.DisconnectAsync().ConfigureAwait(false);
        await environment.UpdateWarsAsync(DateTime.UtcNow).ConfigureAwait(false);

        Assert.That(score.HasEnded, Is.True);
        Assert.That(score.Winners, Is.Null);
        AssertThatNobodyIsAtWar(environment, bots);
    }

    /// <summary>
    /// Tests that the side with the higher score wins when the time is over.
    /// </summary>
    [Test]
    public async ValueTask HigherScoreWinsAfterTheTimeLimitAsync()
    {
        var (environment, bots, player) = await CreateAsync(40).ConfigureAwait(false);
        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        var score = player.GuildWarContext!.Score;
        score.IncreaseSecondGuildScore();

        await environment.UpdateWarsAsync(DateTime.UtcNow.AddMinutes(29)).ConfigureAwait(false);
        Assert.That(score.HasEnded, Is.False);
        await environment.UpdateWarsAsync(DateTime.UtcNow.AddMinutes(31)).ConfigureAwait(false);

        Assert.That(score.Winners, Is.EqualTo(GuildWarTeam.Second));
        Assert.That(player.GuildWarContext, Is.Null);
        AssertThatNobodyIsAtWar(environment, bots);
    }

    /// <summary>
    /// Tests that a draw is cancelled at last, when nobody scores in the sudden death.
    /// </summary>
    [Test]
    public async ValueTask EndlessDrawIsCancelledAsync()
    {
        var (environment, bots, player) = await CreateAsync(20).ConfigureAwait(false);
        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        var score = player.GuildWarContext!.Score;

        await environment.UpdateWarsAsync(DateTime.UtcNow.AddMinutes(31)).ConfigureAwait(false);
        await environment.UpdateWarsAsync(DateTime.UtcNow.AddMinutes(32)).ConfigureAwait(false);
        Assert.That(score.IsSuddenDeath, Is.True);
        Assert.That(score.HasEnded, Is.False);
        await environment.UpdateWarsAsync(DateTime.UtcNow.AddMinutes(38)).ConfigureAwait(false);

        Assert.That(score.HasEnded, Is.True);
        Assert.That(score.Winners, Is.Null);
        AssertThatNobodyIsAtWar(environment, bots);
    }

    /// <summary>
    /// Tests that the score of the war ends it at the raised limit, and that all kills up to it count.
    /// </summary>
    [Test]
    public async ValueTask WarEndsAtTheRaisedScoreAsync()
    {
        var (environment, bots, player) = await CreateAsync(100).ConfigureAwait(false);
        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        var score = player.GuildWarContext!.Score;

        for (var i = 0; i < 199; i++)
        {
            score.IncreaseSecondGuildScore();
        }

        Assert.That(score.HasEnded, Is.False);
        Assert.That(score.SecondGuildScore, Is.EqualTo(199));
        score.IncreaseSecondGuildScore();

        Assert.That(score.Winners, Is.EqualTo(GuildWarTeam.Second));
        await environment.UpdateWarsAsync(DateTime.UtcNow).ConfigureAwait(false);
        AssertThatNobodyIsAtWar(environment, bots);
    }

    /// <summary>
    /// Tests that the player gets the result of the war once, from the point of view of the own side.
    /// </summary>
    /// <param name="playerScore">The score of the side of the player.</param>
    /// <param name="botScore">The score of the side of the bots.</param>
    /// <param name="expected">The expected message.</param>
    [TestCase(200, 150, "胜利！你方以 200 : 150 赢得了与 {0} 的盟战。")]
    [TestCase(150, 200, "战败！你方以 150 : 200 输掉了与 {0} 的盟战。")]
    [TestCase(15, 20, "与 {0} 的盟战没有分出胜负，比分 15 : 20。")]
    public async ValueTask PlayerGetsTheResultAsync(int playerScore, int botScore, string expected)
    {
        var (environment, _, player) = await CreateAsync(100).ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo("zh-CN");
        var guild = environment.Camps.GetGuilds(BotCamp.Enemy)[0];
        await environment.RequestWarAsync(player, guild).ConfigureAwait(false);
        var context = player.GuildWarContext!;
        expected = string.Format(CultureInfo.InvariantCulture, expected, context.EnemyTeamName);
        var messages = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(view => view.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback((string message, MessageType _) => messages.Add(message))
            .Returns(ValueTask.CompletedTask);

        for (var i = 0; i < Math.Max(playerScore, botScore); i++)
        {
            if (i < Math.Min(playerScore, botScore) || playerScore > botScore)
            {
                IncreaseScore(context.Score, context.Team);
            }

            if (i < Math.Min(playerScore, botScore) || botScore > playerScore)
            {
                IncreaseScore(context.Score, context.Team == GuildWarTeam.First ? GuildWarTeam.Second : GuildWarTeam.First);
            }
        }

        context.Score.Cancel();
        await environment.UpdateWarsAsync(DateTime.UtcNow).ConfigureAwait(false);
        await environment.UpdateWarsAsync(DateTime.UtcNow).ConfigureAwait(false);

        Assert.That(messages, Is.EqualTo(new[] { expected }));
    }

    /// <summary>
    /// Tests that the bots of the camps may only fight each other and the player during a war.
    /// </summary>
    [Test]
    public async ValueTask CampsOnlyFightDuringAWarAsync()
    {
        var (environment, bots, player) = await CreateAsync(20).ConfigureAwait(false);
        var ally = bots.Last(bot => environment.Camps.GetCamp(bot) == BotCamp.Ally);
        var enemy = bots.Last(bot => environment.Camps.GetCamp(bot) == BotCamp.Enemy);
        Assert.Multiple(() =>
        {
            Assert.That(BotPvpRules.IsLegalPvpTarget(enemy, player), Is.False);
            Assert.That(BotPvpRules.IsLegalPvpTarget(enemy, ally), Is.False);
            Assert.That(BotPvpRules.IsLegalPvpTarget(ally, enemy), Is.False);
        });

        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(BotPvpRules.IsLegalPvpTarget(enemy, player), Is.True);
            Assert.That(BotPvpRules.IsLegalPvpTarget(enemy, ally), Is.True);
            Assert.That(BotPvpRules.IsLegalPvpTarget(ally, enemy), Is.True);
            Assert.That(BotPvpRules.IsLegalPvpTarget(ally, player), Is.False);
        });
    }

    /// <summary>
    /// Tests that a bot of the enemy camp defends itself against a player who attacks it, although the
    /// game knows no self-defense between rival guilds.
    /// </summary>
    [Test]
    public async ValueTask EnemyDefendsItselfOutsideOfAWarAsync()
    {
        var (environment, bots, player) = await CreateAsync(20).ConfigureAwait(false);
        var enemy = bots.First(bot => environment.Camps.GetCamp(bot) == BotCamp.Enemy);
        var otherEnemy = bots.Last(bot => environment.Camps.GetCamp(bot) == BotCamp.Enemy);

        enemy.RegisterAggressor(player);

        Assert.That(BotPvpRules.IsLegalPvpTarget(enemy, player), Is.True);
        Assert.That(BotPvpRules.IsLegalPvpTarget(otherEnemy, player), Is.False);
    }

    /// <summary>
    /// Tests that a fighter strikes an opponent next to it, but no comrade.
    /// </summary>
    [Test]
    public async ValueTask FighterStrikesOpponentInRangeAsync()
    {
        var (environment, _, player) = await CreateAsync(20).ConfigureAwait(false);
        var botMaster = await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        await botMaster.MoveAsync(new Point(200, 200)).ConfigureAwait(false);
        await player.MoveAsync(new Point(201, 200)).ConfigureAwait(false);
        botMaster.HuntingOrigin = botMaster.Position;
        var settings = new BotMuHelperSettings();
        var combatHandler = new CombatHandler(botMaster, settings, new MovementHandler(botMaster, settings));

        // The first tick only notices the opponent, because the bot has a human-like reaction time.
        await combatHandler.PerformAttackAsync().ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        var before = DateTime.UtcNow;
        await combatHandler.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(botMaster.LastAttackUtc, Is.GreaterThanOrEqualTo(before));
    }

    /// <summary>
    /// Tests that a fighter marches at an opponent who is far away.
    /// </summary>
    [Test]
    public async ValueTask FighterMarchesAtOpponentAsync()
    {
        var (environment, _, player) = await CreateAsync(20).ConfigureAwait(false);
        var botMaster = await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        await botMaster.MoveAsync(new Point(150, 100)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(botMaster);

        var isFighting = await navigator.TryFightBattleAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);

        Assert.That(isFighting, Is.True);
        Assert.That(botMaster.IsWalking, Is.True);
    }

    /// <summary>
    /// Tests that a fighter waits outside of the safezone as long as all opponents are in it.
    /// </summary>
    [Test]
    public async ValueTask FighterDoesNotEnterTheSafezoneAsync()
    {
        var (environment, bots, player) = await CreateAsync(20, new BotGuildConfiguration { JoinPlayerAlliance = false }).ConfigureAwait(false);
        var botMaster = await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        await player.MoveAsync(new Point(10, 100)).ConfigureAwait(false);
        await botMaster.MoveAsync(new Point(60, 100)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(botMaster);

        await navigator.TryFightBattleAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);

        Assert.That(botMaster.Battle!.FindNearestOpponent(botMaster, environment.Map), Is.Null);
        Assert.That(botMaster.IsWalking, Is.True);
        Assert.That(botMaster.WalkTarget.X, Is.InRange(BotGuildTestEnvironment.SafezoneWidth, 60));
    }

    /// <summary>
    /// Tests that the bots go back to their routine after the war.
    /// </summary>
    [Test]
    public async ValueTask FighterReturnsToItsRoutineAfterTheWarAsync()
    {
        var (environment, _, player) = await CreateAsync(20).ConfigureAwait(false);
        var botMaster = await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        player.GuildWarContext!.Score.Cancel();
        await using var navigator = new BotNavigator(botMaster);

        var isFighting = await navigator.TryFightBattleAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);

        Assert.That(isFighting, Is.False);
        Assert.That(botMaster.Battle, Is.Null);
    }

    /// <summary>
    /// Measures what a battle of 100 fighters costs: the regular update, and the search of the opponents
    /// which every bot does twice a second.
    /// </summary>
    [Test]
    public async ValueTask BigBattleIsCheapAsync()
    {
        var (environment, bots, player) = await CreateAsync(100).ConfigureAwait(false);
        await environment.RequestWarAsync(player, environment.Camps.GetGuilds(BotCamp.Enemy)[0]).ConfigureAwait(false);
        const int rounds = 100;

        var updates = Stopwatch.StartNew();
        for (var i = 0; i < rounds; i++)
        {
            await environment.UpdateWarsAsync(DateTime.UtcNow).ConfigureAwait(false);
        }

        updates.Stop();
        var fighters = bots.Where(bot => bot.Battle is not null).ToList();
        var searches = Stopwatch.StartNew();
        for (var i = 0; i < rounds; i++)
        {
            foreach (var fighter in fighters)
            {
                fighter.Battle!.FindNearestOpponent(fighter, environment.Map);
            }
        }

        searches.Stop();
        TestContext.Out.WriteLine($"One update of the war: {updates.Elapsed.TotalMilliseconds / rounds:0.000} ms, one search of all {fighters.Count} fighters: {searches.Elapsed.TotalMilliseconds / rounds:0.000} ms.");

        // Generous limits, so that a slow build machine doesn't fail.
        Assert.That(updates.Elapsed.TotalMilliseconds / rounds, Is.LessThan(100));
        Assert.That(searches.Elapsed.TotalMilliseconds / rounds, Is.LessThan(50));
    }

    private static async ValueTask<(BotGuildTestEnvironment Environment, List<OfflinePlayer> Bots, Player Player)> CreateAsync(int botCount, BotGuildConfiguration? configuration = null)
    {
        var environment = BotGuildTestEnvironment.Create(configuration);
        var bots = await environment.AddBotsAsync(botCount, 100, 250).ConfigureAwait(false);
        var player = await environment.AddHumanGuildMasterAsync("Hero", "Heroes").ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        return (environment, bots, player);
    }

    private static void IncreaseScore(GuildWarScore score, GuildWarTeam team)
    {
        if (team == GuildWarTeam.First)
        {
            score.IncreaseFirstGuildScore();
        }
        else
        {
            score.IncreaseSecondGuildScore();
        }
    }

    private static void AssertThatNobodyIsAtWar(BotGuildTestEnvironment environment, IEnumerable<OfflinePlayer> bots)
    {
        Assert.Multiple(() =>
        {
            Assert.That(bots.Select(bot => bot.GuildWarContext), Is.All.Null);
            Assert.That(bots.Select(bot => bot.Battle), Is.All.Null);
            Assert.That(environment.PlugIn.GetWarHandler(environment.Context).Battles, Is.Empty);
        });
    }
}
