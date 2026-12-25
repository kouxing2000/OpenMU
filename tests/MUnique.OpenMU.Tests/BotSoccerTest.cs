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
    [Test]
    public void TacticsScoreFromEverywhere()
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
                        var kick = BotSoccerTactics.FindKick(grid, ball, player, ownGoal, targetGoal, () => random.NextDouble() * 1.5);
                        Assert.That(kick, Is.Not.Null, $"No way to kick the ball at {ball}.");
                        Assert.That(SoccerBall.GetKickTarget(grid, ball, kick!.StandingPlace.GetDirectionTo(ball), false), Is.EqualTo(kick.Target));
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
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 159), LeftGoal, RightGoal), Is.True);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 158), LeftGoal, RightGoal), Is.True);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 161), LeftGoal, RightGoal), Is.False);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(61, 160), LeftGoal, RightGoal), Is.False);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, new Point(62, 157), LeftGoal, RightGoal), Is.False);
            Assert.That(BotSoccerTactics.IsGoodPlaceToKick(grid, ball, ball, LeftGoal, RightGoal), Is.False);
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
}
