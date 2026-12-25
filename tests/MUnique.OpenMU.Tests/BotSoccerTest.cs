// <copyright file="BotSoccerTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Skills;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests for the soccer matches between a player and the bots.
/// </summary>
[TestFixture]
internal class BotSoccerTest
{
    private const short FieldNumber = 6;

    private static readonly Rectangle LeftGoal = CreateRectangle(61, 139, 63, 140);
    private static readonly Rectangle RightGoal = CreateRectangle(61, 181, 63, 182);

    /// <summary>
    /// Tests that a ball which hits a wall bounces back, and that it stays where it is when it's hit
    /// from nowhere.
    /// </summary>
    /// <param name="x">The x coordinate of the ball.</param>
    /// <param name="y">The y coordinate of the ball.</param>
    /// <param name="direction">The direction of the kick.</param>
    /// <param name="expectedX">The expected x coordinate.</param>
    /// <param name="expectedY">The expected y coordinate.</param>
    [TestCase(62, 160, Direction.NorthEast, 62, 162)]
    [TestCase(62, 160, Direction.West, 60, 158)]
    [TestCase(62, 160, Direction.Undefined, 62, 160)]
    [TestCase(55, 160, Direction.NorthWest, 57, 160, Description = "At the left wall, straight at it")]
    [TestCase(56, 160, Direction.NorthWest, 56, 160, Description = "One tile to the wall, and one back")]
    [TestCase(55, 160, Direction.North, 57, 162, Description = "At the left wall, along it")]
    [TestCase(55, 142, Direction.West, 57, 144, Description = "Out of the corner")]
    [TestCase(62, 142, Direction.SouthWest, 62, 140, Description = "Into the goal")]
    public void BallBouncesOffTheWalls(byte x, byte y, Direction direction, byte expectedX, byte expectedY)
    {
        Assert.That(SoccerBall.GetKickTarget(CreateGrid(), new Point(x, y), direction, false), Is.EqualTo(new Point(expectedX, expectedY)));
    }

    /// <summary>
    /// Tests that a single bot can bring the ball from every tile of the field into the goal of the
    /// opponents, for both directions, and never into the own one.
    /// </summary>
    /// <param name="range">The range of the kick.</param>
    /// <param name="withSkill">Whether the bot uses a skill.</param>
    [TestCase(2, false)]
    [TestCase(2, true)]
    [TestCase(6, true)]
    public void TacticsScoreFromEverywhere(int range, bool withSkill)
    {
        var grid = CreateGrid();
        var random = new Random(1);
        foreach (var (ownGoal, targetGoal) in new[] { (LeftGoal, RightGoal), (RightGoal, LeftGoal) })
        {
            for (byte x = 55; x <= 69; x++)
            {
                for (byte y = 142; y <= 179; y++)
                {
                    var ball = new Point(x, y);
                    if (grid[x, y] != 1)
                    {
                        continue;
                    }

                    var player = new Point((byte)random.Next(55, 70), (byte)random.Next(142, 180));
                    var kicks = 0;
                    while (!ball.IsWithinBoundsOf(targetGoal))
                    {
                        var kick = BotSoccerTactics.FindKick(grid, ball, player, ownGoal, targetGoal, range, withSkill, () => random.NextDouble() * 1.5);
                        Assert.That(kick, Is.Not.Null, $"No way to kick the ball at {ball}.");
                        Assert.That(SoccerBall.GetKickTarget(grid, ball, kick!.StandingPlace.GetDirectionTo(ball), withSkill), Is.EqualTo(kick.Target));
                        Assert.That(kick.Target.IsWithinBoundsOf(ownGoal), Is.False, $"Own goal from {ball}.");
                        player = kick.StandingPlace;
                        ball = kick.Target;
                        Assert.That(++kicks, Is.LessThan(60), $"No goal from {x}, {y}.");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Tests that the bot kicks from where it stands only when that helps.
    /// </summary>
    [Test]
    public void BotDoesNotKickBackwards()
    {
        var grid = CreateGrid();
        var ball = new Point(62, 160);

        Assert.Multiple(() =>
        {
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 159), LeftGoal, RightGoal, 2, false), Is.True);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 158), LeftGoal, RightGoal, 2, false), Is.True);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 161), LeftGoal, RightGoal, 2, false), Is.False);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(61, 160), LeftGoal, RightGoal, 2, false), Is.False);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 157), LeftGoal, RightGoal, 2, false), Is.False);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 154), LeftGoal, RightGoal, 6, true), Is.True);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 166), LeftGoal, RightGoal, 6, true), Is.False);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, ball, LeftGoal, RightGoal, 2, false), Is.False);
        });
    }

    /// <summary>
    /// Tests the tactics in whole matches of five minutes: there should be goals, but not too many, for both
    /// teams, and nearly every kick should bring the ball closer to the goal of the opponents.
    /// </summary>
    /// <param name="teamSize">The number of players per team.</param>
    [TestCase(3)]
    [TestCase(5)]
    [TestCase(11)]
    public void MatchesHaveGoals(int teamSize)
    {
        const int matches = 40;
        var grid = CreateGrid();
        var random = new Random(teamSize);
        int redGoals = 0, blueGoals = 0, kicks = 0, forwardKicks = 0;
        for (var match = 0; match < matches; match++)
        {
            var result = SimulateMatch(grid, teamSize, random);
            redGoals += result.RedGoals;
            blueGoals += result.BlueGoals;
            kicks += result.Kicks;
            forwardKicks += result.ForwardKicks;
        }

        TestContext.Out.WriteLine($"{teamSize} per team: {(double)redGoals / matches:f1} : {(double)blueGoals / matches:f1}, {(double)kicks / matches:f0} kicks, {100.0 * forwardKicks / kicks:f0} % forward");
        Assert.Multiple(() =>
        {
            Assert.That((double)(redGoals + blueGoals) / matches, Is.InRange(1.0, 9.0));
            Assert.That((double)redGoals / (redGoals + blueGoals), Is.InRange(0.25, 0.75));
            Assert.That((double)forwardKicks / kicks, Is.GreaterThan(0.8));
        });
    }

    /// <summary>
    /// Tests which skills are suitable to kick the ball: aimed ones, shots in a line and those of the close
    /// combat, but not the ones which hit everything in a wide area, because the direction isn't clear then.
    /// </summary>
    /// <param name="name">The name of the skill.</param>
    /// <param name="number">The number of the skill.</param>
    /// <param name="type">The type of the skill.</param>
    /// <param name="range">The range of the skill.</param>
    /// <param name="isLine">Whether it shoots in a line.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase("Aqua Beam", 12, SkillType.AreaSkillAutomaticHits, 6, true, true)]
    [TestCase("Triple Shot", 24, SkillType.AreaSkillAutomaticHits, 6, true, true)]
    [TestCase("Multi-Shot", 235, SkillType.AreaSkillAutomaticHits, 6, true, true)]
    [TestCase("Fire Ball", 4, SkillType.DirectHit, 6, false, true)]
    [TestCase("Cyclone", 22, SkillType.DirectHit, 2, false, true)]
    [TestCase("Twisting Slash", 41, SkillType.AreaSkillAutomaticHits, 2, false, true)]
    [TestCase("Evil Spirit", 9, SkillType.AreaSkillAutomaticHits, 7, false, false)]
    [TestCase("Ice Storm", 39, SkillType.AreaSkillAutomaticHits, 6, false, false)]
    [TestCase("Heal", 26, SkillType.Regeneration, 6, false, false)]
    public void OnlySkillsWithADirectionKickTheBall(string name, short number, SkillType type, short range, bool isLine, bool expected)
    {
        Assert.That(BotNavigator.IsKickSkill(CreateSkill(number, type, range, isLine)), Is.EqualTo(expected), name);
    }

    /// <summary>
    /// Tests that a bot attacks an opponent who is after the ball or next to it, but nobody else.
    /// </summary>
    [Test]
    public void OnlyOpponentsInTheWayAreAttacked()
    {
        var player = new Point(60, 150);
        var ball = new Point(62, 160);
        Assert.Multiple(() =>
        {
            Assert.That(BotSoccerTactics.IsWorthAttacking(player, new Point(62, 156), ball), Is.True, "after the ball");
            Assert.That(BotSoccerTactics.IsWorthAttacking(player, new Point(62, 151), ball), Is.True, "next to the player");
            Assert.That(BotSoccerTactics.IsWorthAttacking(player, new Point(63, 150), ball), Is.False, "far from both");
        });
    }

    /// <summary>
    /// Tests that both teams get the same size, that the bots have a similar level like the player, and
    /// that the opponents come from one guild of the enemy camp.
    /// </summary>
    [Test]
    public async ValueTask TeamsAreEqualAndFromBothCampsAsync()
    {
        var (environment, _, player, handler) = await CreateAsync().ConfigureAwait(false);

        Assert.That(await handler.StartAsync(player, 5, DateTime.UtcNow).ConfigureAwait(false), Is.EqualTo(BotSoccerStartResult.Success));

        var match = handler.Match!;
        Assert.Multiple(() =>
        {
            Assert.That(match.RedTeam, Has.Count.EqualTo(5));
            Assert.That(match.BlueTeam, Has.Count.EqualTo(5));
            Assert.That(match.RedTeam[0], Is.SameAs(player));
            Assert.That(match.RedTeam.Skip(1).Select(environment.Camps.GetCamp), Is.All.EqualTo(BotCamp.Ally));
            Assert.That(match.BlueTeam.Select(environment.Camps.GetCamp), Is.All.EqualTo(BotCamp.Enemy));
            Assert.That(match.BlueTeam.Select(bot => bot.GuildStatus!.GuildId).Distinct().Count(), Is.EqualTo(1));
            Assert.That(match.RedTeam.Skip(1).Select(bot => Math.Abs(bot.Level - player.Level)), Is.All.LessThan(60));
            Assert.That(match.Players.Select(p => p.GuildWarContext?.Score), Is.All.SameAs(match.Score));
            Assert.That(match.RedTeam.Select(p => p.GuildWarContext!.Team), Is.All.EqualTo(GuildWarTeam.First));
            Assert.That(match.BlueTeam.Select(p => p.GuildWarContext!.Team), Is.All.EqualTo(GuildWarTeam.Second));
            Assert.That(match.Players.OfType<OfflinePlayer>().Select(bot => bot.SoccerMatch), Is.All.SameAs(match));
            Assert.That(match.Map.IsBattleOngoing, Is.True);
        });
    }

    /// <summary>
    /// Tests that among bots of a similar level, the ones close to the player are taken.
    /// </summary>
    [Test]
    public async ValueTask CloseBotsArePreferredAsync()
    {
        var (_, bots, player, handler) = await CreateAsync(150, 170).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.MoveAsync(new Point(200, 200)).ConfigureAwait(false);
        }

        var closest = bots.Where(bot => bot.GuildStatus?.Position != GuildPosition.GuildMaster).Take(8).ToList();
        foreach (var bot in closest)
        {
            await bot.MoveAsync(new Point(102, 100)).ConfigureAwait(false);
        }

        await handler.StartAsync(player, 3, DateTime.UtcNow).ConfigureAwait(false);

        Assert.That(handler.Match!.RedTeam.Skip(1), Is.SubsetOf(closest));
    }

    /// <summary>
    /// Tests that the human members of the party play in the team of the player.
    /// </summary>
    [Test]
    public async ValueTask PartyMembersPlayTogetherAsync()
    {
        var (environment, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        var friend = await environment.AddHumanAsync("Friend", 10).ConfigureAwait(false);
        var party = environment.Context.PartyManager.CreateParty();
        await party.AddAsync(player).ConfigureAwait(false);
        await party.AddAsync(friend).ConfigureAwait(false);

        await handler.StartAsync(player, 1, DateTime.UtcNow).ConfigureAwait(false);

        Assert.That(handler.Match!.RedTeam, Is.EqualTo(new[] { player, friend }));
        Assert.That(handler.Match.BlueTeam, Has.Count.EqualTo(2));
    }

    /// <summary>
    /// Tests that the bots go to their half of the field, and that they play the ball after the kick-off.
    /// </summary>
    [Test]
    public async ValueTask BotsPlayTheBallAsync()
    {
        var (_, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        await handler.StartAsync(player, 5, DateTime.UtcNow.AddMinutes(-1)).ConfigureAwait(false);
        var match = handler.Match!;
        var bots = match.Players.OfType<OfflinePlayer>().ToList();
        var navigators = bots.Select(bot => new BotNavigator(bot)).ToList();
        try
        {
            foreach (var navigator in navigators)
            {
                Assert.That(await navigator.TryPlaySoccerAsync(player.CurrentMap ?? match.Map, CancellationToken.None).ConfigureAwait(false), Is.True);
            }

            foreach (var (bot, navigator) in bots.Zip(navigators).Where(pair => !ReferenceEquals(pair.First.CurrentMap, match.Map)))
            {
                await navigator.TryPlaySoccerAsync(bot.CurrentMap!, CancellationToken.None).ConfigureAwait(false);
            }

            Assert.Multiple(() =>
            {
                Assert.That(bots.Select(bot => bot.CurrentMap), Is.All.SameAs(match.Map));
                Assert.That(bots.Select(bot => bot.Position.Y), Is.All.InRange(142, 180));
            });

            // The bot stands right behind the ball, so it kicks at once.
            var ball = match.Ball!;
            var striker = match.BlueTeam.OfType<OfflinePlayer>().First();
            var position = ball.Position;
            striker.LastAttackUtc = DateTime.MinValue;
            await striker.MoveAsync(new Point(position.X, (byte)(position.Y + 1))).ConfigureAwait(false);
            await navigators[bots.IndexOf(striker)].TryPlaySoccerAsync(match.Map, CancellationToken.None).ConfigureAwait(false);
            Assert.That(ball.Position, Is.EqualTo(new Point(position.X, (byte)(position.Y - 2))));
        }
        finally
        {
            foreach (var navigator in navigators)
            {
                await navigator.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tests that a bot with a skill kicks the ball from a distance, and that it flies further that way.
    /// </summary>
    [Test]
    public async ValueTask BotKicksWithSkillFromDistanceAsync()
    {
        var (_, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        await handler.StartAsync(player, 5, DateTime.UtcNow.AddMinutes(-1)).ConfigureAwait(false);
        var match = handler.Match!;
        var ball = match.Ball!;
        var striker = match.BlueTeam.OfType<OfflinePlayer>().First();
        await striker.SkillList!.AddLearnedSkillAsync(CreateSkill(9, SkillType.AreaSkillAutomaticHits, 7, false)).ConfigureAwait(false);
        await striker.SkillList.AddLearnedSkillAsync(CreateSkill(12, SkillType.AreaSkillAutomaticHits, 6, true)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(striker);
        await navigator.TryPlaySoccerAsync(striker.CurrentMap!, CancellationToken.None).ConfigureAwait(false);
        Assert.That(striker.CurrentMap, Is.SameAs(match.Map));

        var position = ball.Position;
        striker.LastAttackUtc = DateTime.UtcNow;
        await striker.MoveAsync(new Point(position.X, (byte)(position.Y + 6))).ConfigureAwait(false);
        await navigator.TryPlaySoccerAsync(match.Map, CancellationToken.None).ConfigureAwait(false);
        Assert.That(ball.Position, Is.EqualTo(position), "A bot which just attacked an opponent needs a moment.");

        striker.LastAttackUtc = DateTime.MinValue;
        await navigator.TryPlaySoccerAsync(match.Map, CancellationToken.None).ConfigureAwait(false);

        Assert.That(ball.Position, Is.EqualTo(new Point(position.X, (byte)(position.Y - 3))));
    }

    /// <summary>
    /// Tests that the skill of a human player kicks the ball as well, and that all arrows of one shot are one kick.
    /// </summary>
    /// <param name="number">The number of the skill.</param>
    /// <param name="projectiles">The number of projectiles.</param>
    /// <param name="endWidth">The width of the shot at its end.</param>
    [TestCase(12, 1, 1.5f, Description = "Aqua Beam")]
    [TestCase(24, 3, 4.5f, Description = "Triple Shot")]
    public async ValueTask SkillOfHumanKicksTheBallOnceAsync(short number, int projectiles, float endWidth)
    {
        var (_, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        await handler.StartAsync(player, 1, DateTime.UtcNow).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var ball = handler.Match!.Ball!;
        var position = ball.Position;
        var skill = CreateSkill(number, SkillType.AreaSkillAutomaticHits, 6, true);
        skill.AreaSkillSettings = new BasicModel.AreaSkillSettings
        {
            UseFrustumFilter = true,
            FrustumStartWidth = 1.5f,
            FrustumEndWidth = endWidth,
            FrustumDistance = 8,
            ProjectileCount = projectiles,
            MinimumNumberOfHitsPerTarget = 1,
            MaximumNumberOfHitsPerTarget = projectiles,
            HitChancePerDistanceMultiplier = 1,
        };
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);
        await player.MoveAsync(new Point(position.X, (byte)(position.Y - 1))).ConfigureAwait(false);
        var rotation = AreaSkillTargetSelector.ConvertAngleToRotation((float)player.Position.GetAngleDegreeTo(position));

        await new AreaSkillAttackAction().AttackAsync(player, ball.Id, (ushort)number, position, rotation).ConfigureAwait(false);

        Assert.That(ball.Position, Is.EqualTo(new Point(position.X, (byte)(position.Y + 3))));
    }

    /// <summary>
    /// Tests that a bot attacks an opponent at the ball, but not before the kick-off, and not a comrade.
    /// </summary>
    [Test]
    public async ValueTask BotFightsForTheBallAsync()
    {
        var (_, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        await handler.StartAsync(player, 5, DateTime.UtcNow.AddMinutes(-1)).ConfigureAwait(false);
        var match = handler.Match!;
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var ball = match.Ball!.Position;
        var opponent = match.BlueTeam.OfType<OfflinePlayer>().First();
        var comrade = match.RedTeam.OfType<OfflinePlayer>().First();
        foreach (var bot in new[] { opponent, comrade })
        {
            await using var navigator = new BotNavigator(bot);
            await navigator.TryPlaySoccerAsync(bot.CurrentMap!, CancellationToken.None).ConfigureAwait(false);
        }

        await player.MoveAsync(new Point(ball.X, (byte)(ball.Y - 1))).ConfigureAwait(false);
        await comrade.MoveAsync(new Point((byte)(ball.X + 1), (byte)(ball.Y - 1))).ConfigureAwait(false);
        await opponent.MoveAsync(new Point(ball.X, (byte)(ball.Y - 20))).ConfigureAwait(false);
        var settings = new BotMuHelperSettings();
        var comradeCombat = new CombatHandler(comrade, settings, new MovementHandler(comrade, settings));
        var opponentCombat = new CombatHandler(opponent, settings, new MovementHandler(opponent, settings));
        var before = DateTime.UtcNow;

        await comradeCombat.PerformSoccerAttackAsync(match).ConfigureAwait(false);
        Assert.That(comrade.LastAttackUtc, Is.LessThan(before), "There is no opponent in range, only a comrade.");

        await opponent.MoveAsync(new Point(ball.X, ball.Y)).ConfigureAwait(false);
        await opponentCombat.PerformSoccerAttackAsync(match).ConfigureAwait(false);
        Assert.That(opponent.LastAttackUtc, Is.GreaterThanOrEqualTo(before));

        await match.Ball.MoveAsync(new Point(62, 181)).ConfigureAwait(false);
        await comradeCombat.PerformSoccerAttackAsync(match).ConfigureAwait(false);
        Assert.That(comrade.LastAttackUtc, Is.LessThan(before), "Everybody waits for the kick-off after a goal.");
    }

    /// <summary>
    /// Tests that only goals count in a match against bots, although the players may defeat each other.
    /// </summary>
    [Test]
    public async ValueTask DefeatedOpponentsDoNotCountAsync()
    {
        var (_, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        await handler.StartAsync(player, 3, DateTime.UtcNow).ConfigureAwait(false);
        var match = handler.Match!;
        var plugIn = new GuildWarKillScorePlugIn();

        await plugIn.AttackableGotKilledAsync(match.BlueTeam[0], player).ConfigureAwait(false);
        Assert.That(match.Score.FirstGuildScore, Is.Zero);

        var usualScore = new GuildWarScore { MaximumScore = 20 };
        player.GuildWarContext = new GuildWarContext(GuildWarType.Normal, usualScore, GuildWarTeam.First, null);
        await plugIn.AttackableGotKilledAsync(match.BlueTeam[0], player).ConfigureAwait(false);
        Assert.That(usualScore.FirstGuildScore, Is.GreaterThan(0));
    }

    /// <summary>
    /// Tests that five goals win the match, and that everybody is back afterwards.
    /// </summary>
    [Test]
    public async ValueTask FiveGoalsWinAsync()
    {
        var (environment, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        await handler.StartAsync(player, 3, DateTime.UtcNow).ConfigureAwait(false);
        var match = handler.Match!;
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(match.Map));

        for (var goal = 1; goal <= 5; goal++)
        {
            Assert.That(match.IsActive, Is.True);
            await match.Ball!.MoveAsync(new Point(62, 181)).ConfigureAwait(false);
            Assert.That(match.Goals, Is.EqualTo((goal, 0)));
            Assert.That(match.Ball.Position.IsWithinBoundsOf(RightGoal), Is.False, "The ball has to be back in the middle.");
            await handler.UpdateAsync(DateTime.UtcNow).ConfigureAwait(false);
        }

        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(match.Score.Winners, Is.EqualTo(GuildWarTeam.First));
            Assert.That(handler.Match, Is.Null);
            Assert.That(match.Map.IsBattleOngoing, Is.False);
            Assert.That(player.CurrentMap, Is.SameAs(environment.Map));
            Assert.That(player.Position, Is.EqualTo(new Point(100, 100)));
            Assert.That(match.Players.Select(p => p.GuildWarContext), Is.All.Null);
            Assert.That(match.Players.OfType<OfflinePlayer>().Select(bot => bot.SoccerMatch), Is.All.Null);
        });
        Assert.That(await handler.StartAsync(player, 3, DateTime.UtcNow).ConfigureAwait(false), Is.EqualTo(BotSoccerStartResult.Success), "The next match has to be possible.");
    }

    /// <summary>
    /// Tests that the match ends when the player leaves the field, so that the bots don't play forever.
    /// </summary>
    [Test]
    public async ValueTask MatchEndsWithoutHumansAsync()
    {
        var (environment, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;
        await handler.StartAsync(player, 3, now).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await handler.UpdateAsync(now.AddMinutes(1)).ConfigureAwait(false);
        Assert.That(handler.Match, Is.Not.Null);

        await environment.MoveToMapAsync(player, environment.Map).ConfigureAwait(false);
        await handler.UpdateAsync(now.AddMinutes(1).AddSeconds(29)).ConfigureAwait(false);
        Assert.That(handler.Match, Is.Not.Null);

        await handler.UpdateAsync(now.AddMinutes(1).AddSeconds(30)).ConfigureAwait(false);
        Assert.That(handler.Match, Is.Null);
        Assert.That(player.GuildWarContext, Is.Null);
    }

    /// <summary>
    /// Tests that the player can end the match.
    /// </summary>
    [Test]
    public async ValueTask PlayerEndsTheMatchAsync()
    {
        var (_, _, player, handler) = await CreateAsync().ConfigureAwait(false);
        Assert.That(await handler.StopAsync().ConfigureAwait(false), Is.False);
        await handler.StartAsync(player, 3, DateTime.UtcNow).ConfigureAwait(false);
        var match = handler.Match!;

        Assert.That(await handler.StopAsync().ConfigureAwait(false), Is.True);

        Assert.That(handler.Match, Is.Null);
        Assert.That(match.Score.Winners, Is.Null);
        Assert.That(match.Map.IsBattleOngoing, Is.False);
    }

    /// <summary>
    /// Tests that no match starts when there's a reason against it.
    /// </summary>
    [Test]
    public async ValueTask MatchIsRefusedAsync()
    {
        var (environment, bots, player, handler) = await CreateAsync().ConfigureAwait(false);
        var other = await environment.AddHumanAsync("Other").ConfigureAwait(false);
        await handler.StartAsync(player, 3, DateTime.UtcNow).ConfigureAwait(false);

        Assert.That(await handler.StartAsync(player, 3, DateTime.UtcNow).ConfigureAwait(false), Is.EqualTo(BotSoccerStartResult.PlayerIsBusy));
        Assert.That(await handler.StartAsync(other, 3, DateTime.UtcNow).ConfigureAwait(false), Is.EqualTo(BotSoccerStartResult.FieldIsTaken));

        await handler.StopAsync().ConfigureAwait(false);
        foreach (var bot in bots)
        {
            bot.IsAlive = false;
        }

        Assert.That(await handler.StartAsync(other, 3, DateTime.UtcNow).ConfigureAwait(false), Is.EqualTo(BotSoccerStartResult.NoOpponents));

        environment.Context.Configuration.Maps.Remove(environment.Context.Configuration.Maps.First(map => map.Number == FieldNumber));
        Assert.That(await handler.StartAsync(other, 3, DateTime.UtcNow).ConfigureAwait(false), Is.EqualTo(BotSoccerStartResult.NoField));
    }

    /// <summary>
    /// Plays a match of five minutes with nothing but the tactics, in steps of a tenth of a second.
    /// </summary>
    private static (int RedGoals, int BlueGoals, int Kicks, int ForwardKicks) SimulateMatch(byte[,] grid, int teamSize, Random random)
    {
        var kickOffPosition = new Point(63, 160);
        var ball = kickOffPosition;
        int redGoals = 0, blueGoals = 0, kicks = 0, forwardKicks = 0;
        var players = Enumerable.Range(0, teamSize * 2)
            .Select(i => new SimulatedPlayer(i < teamSize, i % teamSize, teamSize > 2 && i % teamSize == teamSize - 1, random.Next(4) > 0))
            .ToList();
        TakePlaces(0);
        for (var time = 0.0; time < 300; time += 0.1)
        {
            foreach (var player in players.Where(p => p.NextAction <= time).OrderBy(_ => random.Next()).ToList())
            {
                var (ownGoal, targetGoal) = player.IsRed ? (LeftGoal, RightGoal) : (RightGoal, LeftGoal);
                if (GetPlaceWithoutBall(player, ownGoal, targetGoal) is { } place)
                {
                    Run(player, place, time);
                    continue;
                }

                var range = player.HasSkill ? 6 : 2;
                var kick = BotSoccerTactics.FindKick(grid, ball, player.Position, ownGoal, targetGoal, range, player.HasSkill, () => random.NextDouble() * 1.5);
                if (kick?.StandingPlace != player.Position
                    && !BotSoccerTactics.IsGoodPlaceToKick(grid, ball, player.Position, ownGoal, targetGoal, range, player.HasSkill))
                {
                    Run(player, kick?.StandingPlace ?? ball, time);
                    continue;
                }

                player.NextAction = time + 0.5;
                if (time < player.NextKick)
                {
                    continue;
                }

                player.NextKick = time + 0.9 + (random.NextDouble() * 0.6);
                var target = SoccerBall.GetKickTarget(grid, ball, player.Position.GetDirectionTo(ball), player.HasSkill);
                kicks++;
                forwardKicks += BotSoccerTactics.GetDistanceToGoal(target, targetGoal) < BotSoccerTactics.GetDistanceToGoal(ball, targetGoal) ? 1 : 0;
                ball = target;
                Assert.That(ball.IsWithinBoundsOf(ownGoal), Is.False, "Own goal.");
                if (ball.IsWithinBoundsOf(targetGoal))
                {
                    redGoals += player.IsRed ? 1 : 0;
                    blueGoals += player.IsRed ? 0 : 1;
                    ball = kickOffPosition;
                    TakePlaces(time + BotSoccerMatch.KickOffDelay.TotalSeconds);
                    break;
                }
            }
        }

        return (redGoals, blueGoals, kicks, forwardKicks);

        void TakePlaces(double time)
        {
            foreach (var player in players)
            {
                player.Position = BotSoccerTactics.GetKickOffPlace(grid, player.IsRed ? LeftGoal : RightGoal, player.IsRed ? RightGoal : LeftGoal, player.Index, player.IsKeeper);
                player.NextAction = time + (random.NextDouble() * 0.5);
            }
        }

        Point? GetPlaceWithoutBall(SimulatedPlayer player, Rectangle ownGoal, Rectangle targetGoal)
        {
            if (player.IsKeeper)
            {
                return BotSoccerTactics.GetDistanceToGoal(ball, ownGoal) <= BotSoccerTactics.KeeperRange
                    ? null
                    : BotSoccerTactics.GetKeeperPlace(grid, ball, ownGoal, targetGoal);
            }

            var rank = players.Where(p => p.IsRed == player.IsRed && !p.IsKeeper).OrderBy(p => BotSoccerTactics.GetSteps(p.Position, ball)).ToList().IndexOf(player);
            var chasers = BotSoccerTactics.GetChaserCount(teamSize);
            return rank < chasers ? null : BotSoccerTactics.GetSupportPlace(grid, ball, ownGoal, targetGoal, rank - chasers);
        }

        void Run(SimulatedPlayer player, Point target, double time)
        {
            var steps = 0;
            while (steps < 3 && player.Position != target)
            {
                var next = new Point((byte)(player.Position.X + Math.Sign(target.X - player.Position.X)), (byte)(player.Position.Y + Math.Sign(target.Y - player.Position.Y)));
                if (grid[next.X, next.Y] != 1)
                {
                    break;
                }

                player.Position = next;
                steps++;
            }

            player.NextAction = time + Math.Max(0.5, steps * 0.3);
        }
    }

    private static Skill CreateSkill(short number, SkillType type, short range, bool isLine)
        => new BasicModel.Skill
        {
            Number = number,
            SkillType = type,
            Range = range,
            DamageType = DamageType.Wizardry,
            AttackDamage = 80,
            AreaSkillSettings = new BasicModel.AreaSkillSettings { UseFrustumFilter = isLine },
        };

    private static async ValueTask<(BotGuildTestEnvironment Environment, List<OfflinePlayer> Bots, Player Player, BotSoccerHandler Handler)> CreateAsync(int minimumLevel = 100, int maximumLevel = 300)
    {
        var environment = BotGuildTestEnvironment.Create();
        environment.Context.Configuration.Maps.Add(CreateFieldDefinition());
        var bots = await environment.AddBotsAsync(80, minimumLevel, maximumLevel).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Player", 160).ConfigureAwait(false);
        return (environment, bots, player, new BotSoccerHandler(environment.Context, NullLogger.Instance));
    }

    private static GameMapDefinition CreateFieldDefinition()
    {
        var grid = CreateGrid();
        var terrain = new byte[(256 * 256) + 3];
        for (var y = 0; y < 256; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                terrain[3 + (y * 256) + x] = (byte)(grid[x, y] == 1 ? 0 : 4);
            }
        }

        var definition = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = FieldNumber, TerrainData = terrain };
        definition.BattleZone = new BasicModel.BattleZoneDefinition
        {
            Type = BattleType.Soccer,
            Ground = CreateRectangle(55, 141, 69, 180),
            LeftGoal = LeftGoal,
            RightGoal = RightGoal,
        };
        definition.MonsterSpawns.Add(new BasicModel.MonsterSpawnArea
        {
            GameMap = definition,
            MonsterDefinition = new BasicModel.MonsterDefinition { Number = 200, ObjectKind = NpcObjectKind.SoccerBall },
            Quantity = 1,
            X1 = 63,
            X2 = 63,
            Y1 = 160,
            Y2 = 160,
        });
        return definition;
    }

    /// <summary>
    /// Creates the grid of the field like it is in the arena of the game, including the obstacle on it.
    /// </summary>
    private static byte[,] CreateGrid()
    {
        var grid = new byte[256, 256];
        for (var y = 139; y <= 182; y++)
        {
            for (var x = 55; x <= 69; x++)
            {
                var isField = y is >= 142 and <= 179;
                grid[x, y] = (byte)(isField || x is >= 61 and <= 63 ? 1 : 0);
            }
        }

        grid[64, 150] = 0;
        return grid;
    }

    private static Rectangle CreateRectangle(byte x1, byte y1, byte x2, byte y2) => new BasicModel.Rectangle { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };

    private sealed class SimulatedPlayer(bool isRed, int index, bool isKeeper, bool hasSkill)
    {
        public bool IsRed { get; } = isRed;

        public int Index { get; } = index;

        public bool IsKeeper { get; } = isKeeper;

        public bool HasSkill { get; } = hasSkill;

        public Point Position { get; set; }

        public double NextAction { get; set; }

        public double NextKick { get; set; }
    }
}
