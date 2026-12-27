// <copyright file="BotSiegeTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.CastleSiege.Actions;
using MUnique.OpenMU.GameLogic.CastleSiege.Intelligence;
using MUnique.OpenMU.GameLogic.CastleSiege.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.Views.CastleSiege;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Tests for the castle sieges which a player starts against the bots.
/// </summary>
[TestFixture]
internal class BotSiegeTest
{
    private static readonly Point AttackersStart = new(90, 30);

    /// <summary>
    /// Tests that the way through the castle is found in the data of the original game.
    /// </summary>
    [Test]
    public async ValueTask FieldKnowsTheWayThroughTheCastleAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);

        var field = BotSiegeField.TryCreate(environment.Siege.Configuration)!;

        Assert.Multiple(() =>
        {
            Assert.That(field.GateLines.Select(line => line.Count), Is.EqualTo(new[] { 3, 2, 1 }));
            Assert.That(field.GateLines.Select(line => (int)line[0].Y), Is.EqualTo(new[] { 114, 161, 204 }));
            Assert.That((field.HallEntrance.X1, field.HallEntrance.Y1), Is.EqualTo(((byte)93, (byte)242)));
            Assert.That(field.Switches, Is.EqualTo(new[] { new Point(167, 194), new Point(184, 195) }));
            Assert.That(field.IsInHall(field.EntrancePlace), Is.False);
            Assert.That(field.IsInHall(new Point(175, 203)), Is.True);
        });
    }

    /// <summary>
    /// Tests that the attackers get to all places in front of a gate, but not behind it, until one gate of
    /// each line is broken, and that all places in the hall are connected.
    /// </summary>
    [Test]
    public async ValueTask PlacesAreReachableWhenTheGatesAreBrokenAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        var (field, grid) = (environment.Battle.Field, environment.Battle.Map.Terrain.AIgrid);
        var from = AttackersStart;
        var pathFinder = BotNavigator.CreateTravelPathFinder();

        foreach (var line in field.GateLines)
        {
            foreach (var gate in line)
            {
                for (var index = 0; index < 20; index++)
                {
                    var close = field.GetPlaceAtGate(gate, true, 1, 2, index);
                    var far = field.GetPlaceAtGate(gate, true, 4, 6, index);
                    var behind = field.GetPlaceAtGate(gate, false, 3, 7, index);
                    Assert.That(BotSiegeField.GetDistance(close, gate), Is.InRange(1, 2), $"In front of {gate}");
                    Assert.That(BotSiegeField.GetDistance(far, gate), Is.InRange(4, 6), $"In front of {gate}");
                    Assert.That(BotSiegeField.GetDistance(behind, gate), Is.InRange(3, 7), $"Behind {gate}");
                    Assert.That(field.IsOutside(close, gate) && field.IsOutside(far, gate) && !field.IsOutside(behind, gate), Is.True);
                    Assert.That(IsReachable(from, close), Is.True, $"{close} in front of {gate}");
                    Assert.That(IsReachable(from, far), Is.True, $"{far} in front of {gate}");
                    Assert.That(IsReachable(from, behind), Is.False, $"{behind} behind {gate}");
                }
            }

            await environment.DestroyGateAsync(line[^1]).ConfigureAwait(false);
        }

        Assert.That(IsReachable(from, field.EntrancePlace), Is.True, "The entrance to the hall");
        Assert.That(IsReachable(from, field.Crown), Is.False, "The hall is only reached through its entrance.");
        foreach (var center in field.Switches.Append(field.Crown))
        {
            for (var index = 0; index < 20; index++)
            {
                var place = field.GetPlaceInHall(center, 2, 4, index);
                Assert.That(field.IsInHall(place) && IsReachable(new Point(175, 203), place), Is.True, $"{place} in the hall");
            }

            Assert.That(BotSiegeField.GetDistance(field.GetPlaceInHall(center, 0, 1, 0), center), Is.LessThanOrEqualTo(1), $"At {center}");
        }

        bool IsReachable(Point start, Point end)
        {
            pathFinder.ResetPathFinder();
            return start == end || pathFinder.FindPath(start, end, grid, true)?.Count > 0;
        }
    }

    /// <summary>
    /// Tests how many defenders guard which line.
    /// </summary>
    /// <param name="count">The number of defenders.</param>
    /// <param name="hallGuards">The wanted number of guards in the hall.</param>
    /// <param name="expected">The expected number per line, and for the hall.</param>
    [TestCase(30, 8, new[] { 11, 6, 5, 8 })]
    [TestCase(9, 8, new[] { 3, 2, 1, 3 })]
    [TestCase(1, 8, new[] { 1, 0, 0, 0 })]
    [TestCase(0, 8, new[] { 0, 0, 0, 0 })]
    public void DefendersAreSpreadOverTheLines(int count, int hallGuards, int[] expected)
    {
        var posts = BotSiege.GetPosts(count, hallGuards, 3);

        Assert.That(posts, Has.Count.EqualTo(count));
        Assert.That(Enumerable.Range(0, 4).Select(post => posts.Count(p => p == post)), Is.EqualTo(expected));
    }

    /// <summary>
    /// Tests that the siege begins without any registration: both alliances come to the castle, the
    /// defenders stand behind the gates and in the hall, and the bots of each side are limited. A player who
    /// defends gets as many allies as opponents.
    /// </summary>
    /// <param name="playerAttacks">Whether the player attacks.</param>
    /// <param name="defenderCount">The expected number of defending bots.</param>
    /// <param name="guardCount">The expected number of them in the hall.</param>
    [TestCase(true, 20, 6)]
    [TestCase(false, 25, 8)]
    public async ValueTask StartBringsBothSidesToTheCastleAsync(bool playerAttacks, int defenderCount, int guardCount)
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(80).ConfigureAwait(false);
        environment.Settings.SiegeMaximumAttackers = 25;
        environment.Settings.SiegeMaximumDefenders = 20;

        await environment.StartAsync(playerAttacks).ConfigureAwait(false);

        var battle = environment.Battle;
        var (attackers, defenders) = (battle.Orders.Where(order => order.IsAttacker).ToList(), battle.Orders.Where(order => !order.IsAttacker).ToList());
        Assert.Multiple(() =>
        {
            Assert.That(environment.Siege.CurrentState, Is.EqualTo(CastleSiegeState.Ready));
            Assert.That(attackers, Has.Count.EqualTo(25));
            Assert.That(defenders, Has.Count.EqualTo(defenderCount));
            Assert.That(battle.Orders, Has.All.Matches<BotSiegeOrder>(order => ReferenceEquals(order.Bot.CurrentMap, battle.Map)));
            Assert.That(attackers, Has.All.Matches<BotSiegeOrder>(order => order.Bot.Position.Y is >= 11 and <= 48));
            Assert.That(environment.Host.CurrentMap, Is.SameAs(battle.Map));
            Assert.That(environment.Host.Position.Y, playerAttacks ? Is.InRange(11, 48) : Is.InRange(144, 154));
            Assert.That(environment.Siege.GetPlayerJoinSide(environment.Host), Is.EqualTo(playerAttacks ? CastleSiegeJoinSide.Attack1 : CastleSiegeJoinSide.Defense));
            Assert.That(attackers.Select(order => environment.Guilds.Camps.GetCamp(order.Bot)), Has.All.EqualTo(playerAttacks ? BotCamp.Ally : BotCamp.Enemy));
            Assert.That(defenders.Select(order => environment.Guilds.Camps.GetCamp(order.Bot)), Has.All.EqualTo(playerAttacks ? BotCamp.Enemy : BotCamp.Ally));
            Assert.That(defenders.Count(order => battle.Field.IsInHall(order.Bot.Position)), Is.EqualTo(guardCount));
            Assert.That(defenders.Where(order => order.Post == 0), Has.All.Matches<BotSiegeOrder>(order => order.Bot.Position.Y is > 115 and < 124));
            Assert.That(battle.GetStandingGates(), Has.Count.EqualTo(6));
            Assert.That(battle.GetStandingGates().Values, Has.All.Matches<CastleSiegeGate>(gate => gate.IsClosed));
        });
    }

    /// <summary>
    /// Tests that nobody lands on a tile on which nobody can stand, because that would bring a defender to the
    /// place where the attackers start.
    /// </summary>
    /// <param name="side">The side.</param>
    /// <param name="minimumY">The lowest coordinate of the area.</param>
    /// <param name="maximumY">The highest coordinate of the area.</param>
    [TestCase(CastleSiegeJoinSide.Attack1, 11, 48)]
    [TestCase(CastleSiegeJoinSide.Defense, 144, 154)]
    public async ValueTask StartingPlacesAreAccessibleAsync(CastleSiegeJoinSide side, int minimumY, int maximumY)
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        await environment.StartAsync().ConfigureAwait(false);

        var places = Enumerable.Range(0, 500).Select(_ => environment.Siege.GetRespawnGate(side)!.GetRandomPoint()).ToList();

        Assert.That(places, Has.All.Matches<Point>(place => environment.Battle.Map.Terrain.WalkMap[place.X, place.Y] && place.Y >= minimumY && place.Y <= maximumY));
        Assert.That(places.Distinct().Count(), Is.GreaterThan(100), "Not everybody comes to the same place.");
    }

    /// <summary>
    /// Tests that only a guild master who is free can start a siege, and only one at once.
    /// </summary>
    [Test]
    public async ValueTask StartIsRefusedAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var other = await environment.Guilds.AddHumanAsync("Other").ConfigureAwait(false);

        Assert.That(await StartAsync(other).ConfigureAwait(false), Is.EqualTo(BotSiegeStartResult.NotGuildMaster));
        environment.Host.IsAlive = false;
        Assert.That(await StartAsync(environment.Host).ConfigureAwait(false), Is.EqualTo(BotSiegeStartResult.PlayerIsBusy));
        environment.Host.IsAlive = true;
        environment.Settings.SiegeMaximumDefenders = 0;
        Assert.That(await StartAsync(environment.Host).ConfigureAwait(false), Is.EqualTo(BotSiegeStartResult.NoOpponents));
        Assert.That(environment.Siege.RequestedBattle, Is.Null);
        environment.Settings.SiegeMaximumDefenders = 10;
        Assert.That(await StartAsync(environment.Host).ConfigureAwait(false), Is.EqualTo(BotSiegeStartResult.Success));
        Assert.That(await StartAsync(environment.Host).ConfigureAwait(false), Is.EqualTo(BotSiegeStartResult.BattleIsOngoing));

        ValueTask<BotSiegeStartResult> StartAsync(Player player) => environment.Handler.StartAsync(player, true, environment.Settings, environment.Now);
    }

    /// <summary>
    /// Tests that the attackers break the gate in front of the player, stick to a gate which is hit
    /// already, and that everybody moves on to the next line when it's broken.
    /// </summary>
    [Test]
    public async ValueTask AttackersBreakOneGatePerLineAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        await environment.PlaceAsync(environment.Host, new Point(119, 30)).ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        Assert.That(GetTargets(), Is.EqualTo(new[] { new Point(119, 114) }), "The closest gate also counts from far away.");
        Assert.That(
            battle.Orders.Where(order => order.IsAttacker).Select(order => BotSiegeField.GetDistance(order.Task!.Place, new Point(119, 114))),
            Is.All.InRange(1, 3),
            "Whoever attacks a gate also has to reach the defenders behind it.");

        battle.GetStandingGates()[new Point(67, 114)].Health -= 1000;
        await environment.TickAsync().ConfigureAwait(false);
        Assert.That(GetTargets(), Is.EqualTo(new[] { new Point(67, 114) }));

        await environment.DestroyGateAsync(new Point(67, 114)).ConfigureAwait(false);
        Assert.That(battle.Stage, Is.EqualTo(1));
        Assert.That(GetTargets(), Has.Count.EqualTo(1));
        Assert.That(GetTargets()[0].Y, Is.EqualTo(161));

        await environment.DestroyGateAsync(new Point(107, 161)).ConfigureAwait(false);
        await environment.DestroyGateAsync(new Point(93, 204)).ConfigureAwait(false);
        Assert.That(battle.Stage, Is.EqualTo(3));
        Assert.That(battle.Orders.Where(order => order.IsAttacker), Has.All.Matches<BotSiegeOrder>(order => order.Task is { Structure: null, Entrance: not null }));

        List<Point> GetTargets() => battle.Orders.Where(order => order.IsAttacker).Select(order => new Point(order.Task!.Structure!.Position.X, order.Task.Structure.Position.Y)).Distinct().ToList();
    }

    /// <summary>
    /// Tests that both sides respawn at similar distances to the gate which is under attack, and so far away from it
    /// that nobody is back in the fight at once. The defenders have the shorter way to the gates, and the attackers to the
    /// hall, when the last gate is broken.
    /// </summary>
    [Test]
    public async ValueTask BothSidesRespawnAtSimilarDistancesAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        await environment.StartAsync().ConfigureAwait(false);
        var (battle, siege) = (environment.Battle, environment.Siege);
        var pathFinder = BotNavigator.CreateTravelPathFinder();
        Assert.That(GetGate(CastleSiegeJoinSide.Attack1).Y1, Is.InRange(siege.Configuration.AttackRespawnArea!.Y1, siege.Configuration.AttackRespawnArea.Y2));
        Assert.That(GetGate(CastleSiegeJoinSide.Defense).Y1, Is.InRange(siege.Configuration.DefenseRespawnArea!.Y1, siege.Configuration.DefenseRespawnArea.Y2));

        await environment.TickAsync(TimeSpan.FromMinutes(environment.Settings.SiegePreparationMinutes)).ConfigureAwait(false);
        await environment.PlaceAsync(environment.Host, new Point(119, 60)).ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        foreach (var gate in new[] { new Point(119, 114), new Point(107, 161), new Point(93, 204) })
        {
            var (inFront, behind) = (battle.Field.GetPlaceAtGate(gate, true, 1, 2, 0), battle.Field.GetPlaceAtGate(gate, false, 2, 3, 0));
            Assert.That(GetSteps(GetCamp(CastleSiegeJoinSide.Attack1), inFront), Is.InRange(27, 34), $"Attackers at {gate}");
            Assert.That(GetGate(CastleSiegeJoinSide.Attack2), Is.SameAs(GetGate(CastleSiegeJoinSide.Attack1)));
            Assert.That(GetSteps(GetCamp(CastleSiegeJoinSide.Defense), behind), Is.InRange(17, 24), $"Defenders at {gate}");
            Assert.That(GetSteps(GetCamp(CastleSiegeJoinSide.Defense), inFront), Is.Zero, "The gate is closed.");
            await environment.DestroyGateAsync(gate).ConfigureAwait(false);
        }

        var (attackers, defenders) = (GetCamp(CastleSiegeJoinSide.Attack1), GetCamp(CastleSiegeJoinSide.Defense));
        var (attackersWay, defendersWay) = (GetSteps(attackers, battle.Field.EntrancePlace), GetSteps(defenders, battle.Field.EntrancePlace));
        Assert.That(attackersWay, Is.InRange(25, 35));
        Assert.That(defendersWay - attackersWay, Is.InRange(15, 25));
        Assert.That(battle.Field.IsOutside(attackers, new Point(93, 204)), Is.False);
        Assert.That(battle.Field.IsOutside(defenders, new Point(93, 204)), Is.True);

        ExitGate GetGate(CastleSiegeJoinSide side) => siege.GetRespawnGate(side)!;

        int GetSteps(Point start, Point end)
        {
            pathFinder.ResetPathFinder();
            return pathFinder.FindPath(start, end, battle.Map.Terrain.AIgrid, true)?.Count ?? 0;
        }

        Point GetCamp(CastleSiegeJoinSide side)
        {
            var camp = GetGate(side);
            var places = Enumerable.Range(camp.X1, camp.X2 - camp.X1 + 1)
                .SelectMany(x => Enumerable.Range(camp.Y1, camp.Y2 - camp.Y1 + 1).Select(y => new Point((byte)x, (byte)y)))
                .ToList();
            Assert.That(places, Has.Count.EqualTo(25), $"{side}");
            Assert.That(places, Has.All.Matches<Point>(place => battle.Map.Terrain.WalkMap[place.X, place.Y]));
            return places[12];
        }
    }

    /// <summary>
    /// Tests that those who hit over a closed gate defend the first line, while the close combat fighters guard the
    /// hall and the other lines, or wait in the second row.
    /// </summary>
    [Test]
    public async ValueTask RangedDefendersGuardTheFirstLineAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(80).ConfigureAwait(false);
        environment.Settings.SiegeMaximumDefenders = 30;
        await environment.StartAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        var defenders = battle.Orders.Where(order => !order.IsAttacker).ToList();
        foreach (var (order, index) in defenders.Select((order, index) => (order, index)))
        {
            order.AttackRange = (byte)(index % 3 == 0 ? 6 : 2);
        }

        await environment.TickAsync(TimeSpan.FromMinutes(environment.Settings.SiegePreparationMinutes)).ConfigureAwait(false);
        for (var i = 0; i < 8; i++)
        {
            await environment.TickAsync().ConfigureAwait(false);
        }

        Assert.That(defenders.Where(order => order.AttackRange == 6), Has.Exactly(10).Matches<BotSiegeOrder>(order => order is { Post: 0, HitsOverGate: true }));
        Assert.That(defenders.Where(order => order.Post == 0 && order.HitsOverGate), Has.All.Matches<BotSiegeOrder>(order => order.Bot.Position.Y is >= 117 and <= 119));
        Assert.That(defenders.Where(order => order.Post == 0 && !order.HitsOverGate), Has.Exactly(1).Matches<BotSiegeOrder>(order => order.Bot.Position.Y is >= 116 and <= 122));
        Assert.That(defenders.Count(order => battle.Field.IsInHall(order.Bot.Position)), Is.EqualTo(environment.Settings.SiegeHallGuards));
    }

    /// <summary>
    /// Tests that a bot walks to the gate and attacks it, and enters the hall when the way is free.
    /// </summary>
    [Test]
    public async ValueTask AttackerDamagesTheGateAndEntersTheHallAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        await environment.PlaceAsync(environment.Host, new Point(93, 90)).ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        var order = battle.Orders.First(o => o.IsAttacker);
        var bot = order.Bot;
        BotSiegeTestEnvironment.MakeStrong(bot);
        await using var navigator = new BotNavigator(bot);
        var gate = battle.GetStandingGates()[new Point(93, 114)];
        await environment.PlaceAsync(bot, new Point(93, 111)).ConfigureAwait(false);

        Assert.That(await navigator.TryFightSiegeAsync(battle.Map, false, CancellationToken.None).ConfigureAwait(false), Is.True);
        Assert.That(bot.IsWalking, Is.True);
        await environment.PlaceAsync(bot, new Point(93, 112)).ConfigureAwait(false);
        var settings = new BotMuHelperSettings();
        var combat = new CombatHandler(bot, settings, new MovementHandler(bot, settings));
        for (var i = 0; i < 40 && gate.Health == gate.MaximumHealth; i++)
        {
            await combat.PerformAttackAsync().ConfigureAwait(false);
            await Task.Delay(50).ConfigureAwait(false);
        }

        Assert.That(gate.Health, Is.LessThan(gate.MaximumHealth));

        foreach (var line in battle.Field.GateLines)
        {
            await environment.DestroyGateAsync(line[0]).ConfigureAwait(false);
        }

        await environment.PlaceAsync(bot, battle.Field.EntrancePlace).ConfigureAwait(false);
        Assert.That(await navigator.TryFightSiegeAsync(battle.Map, false, CancellationToken.None).ConfigureAwait(false), Is.True);
        Assert.That(battle.Field.IsInHall(bot.Position), Is.True);
    }

    /// <summary>
    /// Tests that the bots stop for an opponent as long as they fight for a gate, but not on their way into the hall.
    /// Otherwise, a few attackers in the yard would keep all defenders away from the crown.
    /// </summary>
    /// <param name="isLastGateBroken">Whether the way to the hall is free.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask DefendersHurryIntoTheHallAsync(bool isLastGateBroken)
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        foreach (var line in battle.Field.GateLines.SkipLast(isLastGateBroken ? 0 : 1))
        {
            await environment.DestroyGateAsync(line[0]).ConfigureAwait(false);
        }

        var order = battle.Orders.First(o => !o.IsAttacker);
        var attacker = battle.Orders.First(o => o.IsAttacker).Bot;
        order.Bot.IsAlive = false;
        await environment.TickAsync().ConfigureAwait(false);
        order.Bot.IsAlive = true;
        await environment.PlaceAsync(order.Bot, new Point(93, 194)).ConfigureAwait(false);
        await environment.PlaceAsync(attacker, new Point(93, 198)).ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        await using var navigator = new BotNavigator(order.Bot);
        Assert.That(battle.FindOpponent(order.Bot, 5, 1), Is.SameAs(attacker));

        Assert.That(await navigator.TryFightSiegeAsync(battle.Map, false, CancellationToken.None).ConfigureAwait(false), Is.True);

        Assert.That(order.Task!.Entrance is not null, Is.EqualTo(isLastGateBroken));
        Assert.That(order.Bot.IsWalking, Is.EqualTo(isLastGateBroken));
    }

    /// <summary>
    /// Tests that a bot doesn't look for opponents behind a closed gate, unless it can hit them from there.
    /// </summary>
    [Test]
    public async ValueTask OpponentsBehindClosedGateAreIgnoredAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        var attacker = battle.Orders.First(order => order.IsAttacker).Bot;
        var defender = battle.Orders.First(order => !order.IsAttacker).Bot;
        foreach (var other in battle.Orders.Where(order => !order.IsAttacker && order.Bot != defender))
        {
            await environment.PlaceAsync(other.Bot, new Point(175, 203)).ConfigureAwait(false);
        }

        await environment.PlaceAsync(attacker, new Point(93, 112)).ConfigureAwait(false);
        await environment.PlaceAsync(defender, new Point(93, 117)).ConfigureAwait(false);

        Assert.That(battle.FindOpponent(attacker, 6, 1), Is.Null);
        Assert.That(battle.FindOpponent(attacker, 6, 6), Is.SameAs(defender));
        await environment.DestroyGateAsync(new Point(93, 114)).ConfigureAwait(false);
        Assert.That(battle.FindOpponent(attacker, 6, 1), Is.SameAs(defender));
        Assert.That(BotWarRules.AreOpponents(attacker, defender), Is.True);
        Assert.That(BotPvpRules.IsLegalPvpTarget(attacker, defender), Is.True);
        Assert.That(BotWarRules.AreOpponents(attacker, environment.Host), Is.False);
    }

    /// <summary>
    /// Tests that two bots hold the switches in the hall, that others take over when they die, and that the
    /// crown is left to the player for a while.
    /// </summary>
    [Test]
    public async ValueTask SwitchesAreHeldAndTheCrownIsLeftToThePlayerAsync()
    {
        var environment = await CreateBattleInHallAsync().ConfigureAwait(false);
        var battle = environment.Battle;

        var holders = GetHolders();
        Assert.That(holders, Has.Count.EqualTo(2));
        holders[0].IsAlive = false;
        await environment.TickAsync().ConfigureAwait(false);
        Assert.That(GetHolders(), Has.Count.EqualTo(2));
        Assert.That(GetHolders(), Does.Not.Contain(holders[0]));

        environment.Siege.IsCrownAvailable = true;
        await environment.Handler.UpdateAsync(environment.Now).ConfigureAwait(false);
        Assert.That(GetHolders(), Has.Count.EqualTo(2), "The player should get the crown.");
        await environment.Handler.UpdateAsync(environment.Now.AddSeconds(61)).ConfigureAwait(false);
        Assert.That(GetHolders(), Has.Count.EqualTo(3), "The player doesn't want the crown.");
        Assert.That(battle.Orders.Count(order => order.Task is { HoldsPlace: true } task && BotSiegeField.GetDistance(task.Place, battle.Field.Crown) <= 1), Is.EqualTo(1));

        await environment.PlaceAsync(environment.Host, battle.Field.GetPlaceInHall(battle.Field.Crown, 0, 1, 0)).ConfigureAwait(false);
        await environment.Handler.UpdateAsync(environment.Now.AddSeconds(62)).ConfigureAwait(false);
        Assert.That(GetHolders(), Has.Count.EqualTo(2), "The player is at the crown now.");

        List<OfflinePlayer> GetHolders() => battle.Orders.Where(order => order is { IsAttacker: true, Task.HoldsPlace: true }).Select(order => order.Bot).ToList();
    }

    /// <summary>
    /// Tests that the crown isn't left to the player for another while when all attackers in the hall died meanwhile.
    /// Otherwise, nobody would ever take it when the defenders are strong.
    /// </summary>
    [Test]
    public async ValueTask CrownIsTakenAfterAttackersDiedInHallAsync()
    {
        var environment = await CreateBattleInHallAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        var attackers = battle.Orders.Where(order => order.IsAttacker && battle.Field.IsInHall(order.Bot.Position)).ToList();
        Assert.That(attackers, Is.Not.Empty);

        environment.Siege.IsCrownAvailable = true;
        await environment.Handler.UpdateAsync(environment.Now).ConfigureAwait(false);
        Assert.That(HasCrownTaker(), Is.False, "The player should get the crown.");

        environment.Siege.IsCrownAvailable = false;
        attackers.ForEach(order => order.Bot.IsAlive = false);
        await environment.Handler.UpdateAsync(environment.Now.AddSeconds(30)).ConfigureAwait(false);
        Assert.That(attackers, Has.All.Matches<BotSiegeOrder>(order => order.Task is null));

        attackers.ForEach(order => order.Bot.IsAlive = true);
        await environment.Handler.UpdateAsync(environment.Now.AddSeconds(59)).ConfigureAwait(false);
        Assert.That(HasCrownTaker(), Is.False);
        await environment.Handler.UpdateAsync(environment.Now.AddSeconds(61)).ConfigureAwait(false);
        Assert.That(HasCrownTaker(), Is.True, "The player had the time to take it.");

        bool HasCrownTaker() => attackers.Any(order => order.Task is { HoldsPlace: true } task && BotSiegeField.GetDistance(task.Place, battle.Field.Crown) <= 1);
    }

    /// <summary>
    /// Tests that a bot which just fights beside the crown doesn't seal it, so that it's really left to the
    /// player. Only the bot which was chosen for it later does.
    /// </summary>
    [Test]
    public async ValueTask FightersBesideTheCrownDoNotSealItAsync()
    {
        var environment = await CreateBattleInHallAsync().ConfigureAwait(false);
        var (battle, siege) = (environment.Battle, environment.Siege);
        var crown = siege.NpcController.GetRuntimeSnapshot().Select(npc => npc.SpawnedInstance).OfType<CastleSiegeCrown>().Single();
        using var intelligence = new CastleSiegeCrownIntelligence(siege) { Npc = crown };
        var place = battle.Field.GetPlaceInHall(battle.Field.Crown, 0, 1, 0);
        var fighter = battle.Orders.First(order => order is { IsAttacker: true, Task: { HoldsPlace: false, Entrance: null } }).Bot;

        await environment.PlaceAsync(fighter, place).ConfigureAwait(false);
        await intelligence.TickAsync().ConfigureAwait(false);
        Assert.That(siege.CrownUser, Is.Null, "The bot only fights there.");

        await environment.PlaceAsync(environment.Host, place).ConfigureAwait(false);
        await intelligence.TickAsync().ConfigureAwait(false);
        Assert.That(siege.CrownUser, Is.SameAs(environment.Host));

        await environment.PlaceAsync(environment.Host, new Point(175, 203)).ConfigureAwait(false);
        siege.IsCrownAvailable = true;
        await environment.Handler.UpdateAsync(environment.Now).ConfigureAwait(false);
        await environment.Handler.UpdateAsync(environment.Now.AddSeconds(61)).ConfigureAwait(false);
        var taker = battle.Orders.Single(order => order is { IsAttacker: true, Task.HoldsPlace: true } && BotSiegeField.GetDistance(order.Task!.Place, battle.Field.Crown) <= 1).Bot;
        await environment.PlaceAsync(taker, place).ConfigureAwait(false);
        await intelligence.TickAsync().ConfigureAwait(false);
        Assert.That(siege.CrownUser, Is.SameAs(taker), "The player doesn't want the crown.");
    }

    /// <summary>
    /// Tests that the siege ends as soon as the attackers took the castle, that the owner is stored, and
    /// that everything else is like before.
    /// </summary>
    [Test]
    public async ValueTask CaptureEndsTheSiegeAsync()
    {
        var environment = await CreateBattleInHallAsync().ConfigureAwait(false);
        var origins = environment.Battle.Orders.Select(order => order.Bot).ToList();
        var siege = environment.Siege;
        await CastleSiegeCrownMechanics.ChangeWinnerGuildAsync(siege, environment.Host, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);

        await environment.TickAsync().ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.End));
        for (var i = 0; i < 20; i++)
        {
            await environment.TickAsync().ConfigureAwait(false);
        }

        var hostGuildId = await environment.Guilds.GuildServer.GetPersistentGuildIdAsync(environment.Host.GuildStatus!.GuildId).ConfigureAwait(false);
        var data = await environment.LoadDataAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(environment.Handler.Siege, Is.Null);
            Assert.That(siege.RequestedBattle, Is.Null);
            Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.Notify));
            Assert.That(siege.StateEndTimeUtc, Is.EqualTo(new DateTime(2026, 12, 26, 18, 0, 0)));
            Assert.That(data.IsOccupied, Is.True);
            Assert.That(siege.FinalGuildList.Values, Has.All.Matches<CastleSiegeGuildParticipant>(guild => guild.Side == CastleSiegeJoinSide.Defense));
            Assert.That(origins, Has.All.Matches<OfflinePlayer>(bot => bot.SiegeOrder is null && bot.CurrentMap?.Definition.Number == 0 && bot.Position == new Point(100, 100)));
            Assert.That(siege.NpcController.GetRuntimeSnapshot(), Has.All.Matches<CastleSiegeNpcRuntime>(npc => npc.SpawnedInstance is null));
        });
        Assert.That(data.OwnerGuildId, Is.EqualTo(hostGuildId).Or.EqualTo(siege.FinalGuildList.Values.FirstOrDefault(guild => guild.IsAllianceMaster)?.PersistentGuildId));
    }

    /// <summary>
    /// Tests that the game client learns when the battle starts and ends. Otherwise, it handles the opponents like any
    /// other player who can't be attacked just like that.
    /// </summary>
    [Test]
    public async ValueTask PlayersLearnAboutStartAndEndAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var view = Mock.Get(environment.Host.ViewPlugIns.GetPlugIn<ICastleSiegeBattleStatePlugIn>()!);
        await environment.StartAsync().ConfigureAwait(false);
        Assert.That(GetStates(), Is.Not.Empty.And.All.False);

        view.Invocations.Clear();
        await environment.TickAsync(TimeSpan.FromMinutes(environment.Settings.SiegePreparationMinutes)).ConfigureAwait(false);
        Assert.That(GetStates(), Is.Not.Empty);
        Assert.That(GetStates()[^1], Is.True);
        Assert.That((TimeSpan)view.Invocations[^1].Arguments[1], Is.EqualTo(TimeSpan.FromMinutes(environment.Settings.SiegeDurationMinutes)));

        Assert.That(await environment.Handler.StopAsync().ConfigureAwait(false), Is.True);
        Assert.That(GetStates()[^1], Is.False);

        List<bool> GetStates() => view.Invocations.Select(invocation => (bool)invocation.Arguments[0]).ToList();
    }

    /// <summary>
    /// Tests that the weekly siege doesn't give the castle back to its former owner, when it was taken after the
    /// guilds of the weekly siege had been selected.
    /// </summary>
    [Test]
    public async ValueTask NewOwnerDefendsInTheWeeklySiegeAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var siege = environment.Siege;
        await environment.StartBattleAsync().ConfigureAwait(false);
        await CastleSiegeCrownMechanics.ChangeWinnerGuildAsync(siege, environment.Host, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        await FinishAsync().ConfigureAwait(false);
        var hostGuildId = siege.SiegeData.OwnerGuildId!.Value;
        Assert.That(siege.FinalGuildList[hostGuildId].Side, Is.EqualTo(CastleSiegeJoinSide.Defense));

        await environment.TickAsync(new DateTime(2026, 12, 26, 17, 57, 0) - environment.Now).ConfigureAwait(false);
        await environment.StartBattleAsync(false).ConfigureAwait(false);
        await CastleSiegeCrownMechanics.ChangeWinnerGuildAsync(siege, environment.Battle.Orders.First(order => order.IsAttacker).Bot, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        await FinishAsync().ConfigureAwait(false);

        Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.Ready));
        Assert.That(siege.SiegeData.OwnerGuildId, Is.Not.EqualTo(hostGuildId));
        Assert.That(siege.FinalGuildList[siege.SiegeData.OwnerGuildId!.Value].Side, Is.EqualTo(CastleSiegeJoinSide.Defense));
        Assert.That(siege.FinalGuildList.ContainsKey(hostGuildId), Is.False);
        Assert.That(siege.MiddleOwnerGuildId, Is.EqualTo(siege.SiegeData.OwnerGuildId));

        async ValueTask FinishAsync()
        {
            for (var i = 0; i < 20; i++)
            {
                await environment.TickAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tests that a siege can also be started while the weekly one goes on, as long as nobody attacks there, and that
    /// the castle belongs to the winner afterwards.
    /// </summary>
    /// <param name="hour">The hour at which the siege is started.</param>
    /// <param name="minute">The minute at which the siege is started.</param>
    /// <param name="stateBefore">The state of the weekly siege at the start.</param>
    /// <param name="stateAfter">The state of the weekly siege at the end.</param>
    [TestCase(19, 0, CastleSiegeState.Ready, CastleSiegeState.Ready)]
    [TestCase(20, 30, CastleSiegeState.Start, CastleSiegeState.Start)]
    [TestCase(21, 58, CastleSiegeState.Start, CastleSiegeState.End)]
    [TestCase(22, 3, CastleSiegeState.End, CastleSiegeState.RegisterGuild)]
    public async ValueTask WeeklySiegeWithoutAttackersIsInterruptedAsync(int hour, int minute, CastleSiegeState stateBefore, CastleSiegeState stateAfter)
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var siege = environment.Siege;
        await CaptureAsync(true).ConfigureAwait(false);
        var hostGuildId = siege.SiegeData.OwnerGuildId!.Value;
        siege.Configuration.LordsMixLimitPeriod = LordsMixLimitPeriod.SiegeCycle;
        siege.SiegeData.LordsMixCount = 2;
        await siege.SaveLordsMixCountAsync().ConfigureAwait(false);

        await environment.TickAsync(new DateTime(2026, 12, 26, hour, minute, 0) - environment.Now).ConfigureAwait(false);
        Assert.That(siege.CurrentState, Is.EqualTo(stateBefore));
        Assert.That(siege.FinalGuildList, Is.Not.Empty);
        await CaptureAsync(false).ConfigureAwait(false);

        var data = await environment.LoadDataAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(siege.CurrentState, Is.EqualTo(stateAfter));
            Assert.That(siege.RequestedBattle, Is.Null);
            Assert.That(data.IsOccupied, Is.True);
            Assert.That(data.OwnerGuildId, Is.Not.EqualTo(hostGuildId));
            Assert.That(siege.SiegeData.OwnerGuildId, Is.EqualTo(data.OwnerGuildId));
            Assert.That(siege.FinalGuildList.ContainsKey(hostGuildId), Is.False);
            Assert.That(siege.MiddleOwnerGuildId, Is.EqualTo(stateAfter == CastleSiegeState.RegisterGuild ? null : data.OwnerGuildId));
        });

        // The weekly cycle goes on as usual.
        await environment.TickAsync(new DateTime(2026, 12, 26, 22, 20, 0) - environment.Now).ConfigureAwait(false);
        Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.RegisterGuild));
        Assert.That(siege.FinalGuildList, Is.Empty);
        data = await environment.LoadDataAsync().ConfigureAwait(false);
        Assert.That(data.OwnerGuildId, Is.EqualTo(siege.SiegeData.OwnerGuildId).And.Not.EqualTo(hostGuildId));
        Assert.That(data.LordsMixCount, Is.Zero);

        async ValueTask CaptureAsync(bool playerAttacks)
        {
            await environment.StartBattleAsync(playerAttacks).ConfigureAwait(false);
            var captor = playerAttacks ? environment.Host : environment.Battle.Orders.First(order => order.IsAttacker).Bot;
            await CastleSiegeCrownMechanics.ChangeWinnerGuildAsync(siege, captor, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
            for (var i = 0; i < 20; i++)
            {
                await environment.TickAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tests that the weekly siege isn't interrupted when a guild registered for it, and wants to attack.
    /// </summary>
    [Test]
    public async ValueTask WeeklySiegeWithAttackersIsNotInterruptedAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var siege = environment.Siege;
        await environment.TickAsync(new DateTime(2026, 12, 26, 20, 30, 0) - environment.Now).ConfigureAwait(false);
        Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.Start));
        var attacker = new CastleSiegeGuildParticipant { GuildId = 9999, PersistentGuildId = Guid.NewGuid(), GuildName = "Raiders", Side = CastleSiegeJoinSide.Attack1, IsAllianceMaster = true };
        siege.FinalGuildList[attacker.PersistentGuildId] = attacker;

        var result = await environment.Handler.StartAsync(environment.Host, true, environment.Settings, environment.Now).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(BotSiegeStartResult.BattleIsOngoing));
        Assert.That(siege.RequestedBattle, Is.Null);
        Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.Start));
    }

    /// <summary>
    /// Tests that the defenders win when the time is over, and that the registrations and the structures of
    /// the weekly siege are untouched by it.
    /// </summary>
    [Test]
    public async ValueTask DefendersWinWhenTimeIsOverAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        var before = await environment.LoadDataAsync().ConfigureAwait(false);
        var structures = before.NpcStates.ToDictionary(npc => (npc.MonsterNumber, npc.InstanceId), npc => npc.CurrentHp);
        environment.Settings.SiegeStructureHealthPercent = 50;
        await environment.StartBattleAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        Assert.That(battle.GetStandingGates().Values, Has.All.Matches<CastleSiegeGate>(gate => gate.Health == gate.MaximumHealth / 2));
        await environment.DestroyGateAsync(new Point(93, 114)).ConfigureAwait(false);

        for (var minute = 0; minute < environment.Settings.SiegeDurationMinutes; minute++)
        {
            await environment.TickAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        }

        Assert.That(battle.Battle.IsCaptured, Is.False);
        await environment.TickAsync(TimeSpan.FromSeconds(11)).ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        var after = await environment.LoadDataAsync().ConfigureAwait(false);
        Assert.That(environment.Siege.CurrentState, Is.EqualTo(CastleSiegeState.Notify));
        Assert.That(after.IsOccupied, Is.True);
        Assert.That(after.OwnerGuildId, Is.EqualTo(battle.Battle.InitialOwnerGuildId));
        Assert.That(after.NpcStates.ToDictionary(npc => (npc.MonsterNumber, npc.InstanceId), npc => npc.CurrentHp), Is.EqualTo(structures));
        Assert.That(battle.Orders.Count(order => order.Bot.SiegeOrder is not null), Is.GreaterThan(0), "Not all bots returned yet.");
        await environment.StartAsync().ConfigureAwait(false);
        Assert.That(environment.Battle.Orders.Select(order => order.Bot), Is.EquivalentTo(battle.Orders.Select(order => order.Bot)), "The next siege can begin right away.");
        Assert.That(await environment.Handler.StopAsync().ConfigureAwait(false), Is.True);
        for (var i = 0; i < 8; i++)
        {
            await environment.TickAsync().ConfigureAwait(false);
        }

        Assert.That(environment.Bots, Has.All.Matches<OfflinePlayer>(bot => bot.SiegeOrder is null && bot.CurrentMap?.Definition.Number == 0 && bot.Position == new Point(100, 100)));
    }

    /// <summary>
    /// Tests that nobody wins a canceled siege, and that nothing of it is stored.
    /// </summary>
    [Test]
    public async ValueTask NothingRemainsOfCanceledSiegeAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        await environment.DestroyGateAsync(new Point(93, 114)).ConfigureAwait(false);
        await environment.TickAsync(TimeSpan.FromMinutes(3)).ConfigureAwait(false);

        Assert.That(await environment.Handler.StopAsync().ConfigureAwait(false), Is.True);
        Assert.That(await environment.Handler.StopAsync().ConfigureAwait(false), Is.False);
        var siege = environment.Siege;
        var data = await environment.LoadDataAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(siege.RequestedBattle, Is.Null);
            Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.Notify));
            Assert.That(siege.SiegeData.IsOccupied, Is.False);
            Assert.That(siege.FinalGuildList, Is.Empty);
            Assert.That(data.IsOccupied, Is.False);
            Assert.That(data.OwnerGuildId, Is.Null);
            Assert.That(data.Guilds, Is.Empty);
            Assert.That(data.NpcStates, Has.All.Matches<CastleSiegeNpcState>(npc => npc.CurrentHp >= 1_500_000));
        });
    }

    /// <summary>
    /// Tests that the siege is canceled when no player is there anymore.
    /// </summary>
    [Test]
    public async ValueTask AbandonedSiegeEndsAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        await environment.Guilds.MoveToMapAsync(environment.Host, environment.Guilds.Map).ConfigureAwait(false);

        await environment.TickAsync(TimeSpan.FromMinutes(2)).ConfigureAwait(false);
        Assert.That(environment.Handler.Siege, Is.Not.Null);
        await environment.TickAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        Assert.That(environment.Handler.Siege, Is.Null);
        Assert.That(environment.Siege.RequestedBattle, Is.Null);
    }

    /// <summary>
    /// Tests that a defender who was killed defends the line under attack: from the outside when it came
    /// back in front of a closed gate, and in the hall when the last line is broken.
    /// </summary>
    [Test]
    public async ValueTask KilledDefenderReturnsToTheLineUnderAttackAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        var battle = environment.Battle;
        var order = battle.Orders.First(o => !o.IsAttacker && o.Post == battle.Field.GateLines.Count);
        order.Bot.IsAlive = false;
        await environment.TickAsync().ConfigureAwait(false);
        order.Bot.IsAlive = true;
        await environment.PlaceAsync(order.Bot, new Point(94, 150)).ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        Assert.That(order.Task!.Place.Y, Is.InRange(116, 124));

        await environment.DestroyGateAsync(new Point(93, 114)).ConfigureAwait(false);
        Assert.That(order.Task!.Place.Y, Is.InRange(152, 160), "The next line is closed, so the bot stands in front of it.");

        await environment.DestroyGateAsync(new Point(81, 161)).ConfigureAwait(false);
        await environment.DestroyGateAsync(new Point(93, 204)).ConfigureAwait(false);
        Assert.That(order.Task!.Entrance, Is.Not.Null);
    }

    /// <summary>
    /// Tests that a bot which leaves the team of the player gets a task like the others, and returns to where it
    /// was after the siege.
    /// </summary>
    /// <param name="playerAttacks">Whether the player attacks.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask DismissedEscortFightsOnAsync(bool playerAttacks)
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        var team = (await BotTeamHandler.FormAsync(environment.Host, 2).ConfigureAwait(false)).Members;
        await environment.StartBattleAsync(playerAttacks).ConfigureAwait(false);
        var escorts = environment.Battle.Orders.Where(order => team.Contains(order.Bot)).ToList();
        Assert.That(escorts, Has.Count.EqualTo(2).And.All.Matches<BotSiegeOrder>(order => order is { IsEscort: true, Task: null }));

        await BotTeamHandler.DismissAsync(environment.Host).ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);
        await environment.TickAsync().ConfigureAwait(false);

        Assert.That(escorts, Has.All.Matches<BotSiegeOrder>(order => order is { IsEscort: false, Task: not null }));
        Assert.That(escorts, Has.All.Matches<BotSiegeOrder>(order => ReferenceEquals(order.Bot.CurrentMap, environment.Battle.Map)));

        await environment.Handler.StopAsync().ConfigureAwait(false);
        for (var i = 0; i < 20; i++)
        {
            await environment.TickAsync().ConfigureAwait(false);
        }

        Assert.That(team, Has.All.Matches<OfflinePlayer>(bot => bot.SiegeOrder is null && bot.CurrentMap?.Definition.Number == 0));
    }

    /// <summary>
    /// Tests that a castle lord who takes the castle back in a siege started by the lord keeps the tribute and the taxes,
    /// and that neither can be changed meanwhile, because nothing of it is stored.
    /// </summary>
    [Test]
    public async ValueTask LordKeepsTributeAndTaxesAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var siege = environment.Siege;
        await environment.StartBattleAsync().ConfigureAwait(false);
        await CaptureAsync().ConfigureAwait(false);
        environment.Guilds.Context.Configuration.MaximumInventoryMoney = int.MaxValue;
        siege.SiegeData.TributeMoney = 5_000_000;
        siege.SiegeData.TaxStore = 3;
        await siege.SaveOwnerAsync().ConfigureAwait(false);

        await environment.StartBattleAsync().ConfigureAwait(false);
        siege.SiegeData.TributeMoney = 1000;
        Assert.That(await new CastleSiegeTributeWithdrawAction().WithdrawAsync(environment.Host, siege, 1000).ConfigureAwait(false), Is.False);
        await CaptureAsync().ConfigureAwait(false);

        var data = await environment.LoadDataAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(siege.RequestedBattle, Is.Null);
            Assert.That(data.TributeMoney, Is.EqualTo(5_000_000));
            Assert.That(data.TaxStore, Is.EqualTo(3));
        });

        async ValueTask CaptureAsync()
        {
            await CastleSiegeCrownMechanics.ChangeWinnerGuildAsync(siege, environment.Host, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
            for (var i = 0; i < 20; i++)
            {
                await environment.TickAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tests that the lord can't withdraw the tribute while a requested siege is prepared, because it would come back
    /// when the siege is canceled.
    /// </summary>
    [Test]
    public async ValueTask TributeStaysDuringRequestedSiegeAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var siege = environment.Siege;
        await environment.StartBattleAsync().ConfigureAwait(false);
        await CastleSiegeCrownMechanics.ChangeWinnerGuildAsync(siege, environment.Host, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        for (var i = 0; i < 20; i++)
        {
            await environment.TickAsync().ConfigureAwait(false);
        }

        environment.Guilds.Context.Configuration.MaximumInventoryMoney = int.MaxValue;
        siege.SiegeData.TributeMoney = 5_000_000;
        await siege.SaveOwnerAsync().ConfigureAwait(false);
        await environment.StartAsync(false).ConfigureAwait(false);
        var action = new CastleSiegeTributeWithdrawAction();
        Assert.That(siege.SiegeData.TributeMoney, Is.EqualTo(5_000_000));
        Assert.That(await action.WithdrawAsync(environment.Host, siege, 5_000_000).ConfigureAwait(false), Is.False);

        await environment.Handler.StopAsync().ConfigureAwait(false);
        Assert.That(await action.WithdrawAsync(environment.Host, siege, 5_000_000).ConfigureAwait(false), Is.True);
        Assert.That(siege.SiegeData.TributeMoney, Is.Zero);
    }

    /// <summary>
    /// Tests that the guilds of the weekly siege don't stay selected when its end passed during a requested siege.
    /// </summary>
    [Test]
    public async ValueTask MissedEndOfTheWeeklyCycleIsCleanedUpAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        var siege = environment.Siege;
        await environment.StartBattleAsync().ConfigureAwait(false);
        await CastleSiegeCrownMechanics.ChangeWinnerGuildAsync(siege, environment.Host, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        for (var i = 0; i < 20; i++)
        {
            await environment.TickAsync().ConfigureAwait(false);
        }

        Assert.That((await environment.LoadDataAsync().ConfigureAwait(false)).Guilds, Is.Not.Empty);

        // It's over on Sunday, when the next cycle has begun.
        environment.Settings.SiegeDurationMinutes = 480;
        await environment.TickAsync(new DateTime(2026, 12, 26, 17, 57, 0) - environment.Now).ConfigureAwait(false);
        await environment.StartBattleAsync(false).ConfigureAwait(false);
        for (var minute = 0; minute < 490 && siege.RequestedBattle is not null; minute++)
        {
            await environment.TickAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        }

        Assert.That(siege.RequestedBattle, Is.Null);
        Assert.That(siege.CurrentState, Is.LessThan(CastleSiegeState.Notify));
        Assert.That((await environment.LoadDataAsync().ConfigureAwait(false)).Guilds, Is.Empty);
        Assert.That(siege.FinalGuildList, Is.Empty);
    }

    /// <summary>
    /// Tests that the bots are not available for anything else during the siege, also not in the preparation.
    /// </summary>
    [Test]
    public async ValueTask BotsAreNotAvailableMeanwhileAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync(20).ConfigureAwait(false);
        await environment.StartAsync().ConfigureAwait(false);

        Assert.That(environment.Battle.Orders.Select(order => order.Bot), Has.All.Matches<OfflinePlayer>(bot => !BotPartyHandler.IsAvailable(bot) && BotWarRules.IsAtWar(bot)));
        Assert.That(await BotPartyHandler.TryScheduleAcceptAsync(environment.Battle.Orders[0].Bot, environment.Host).ConfigureAwait(false), Is.False);
    }

    private static async ValueTask<BotSiegeTestEnvironment> CreateBattleInHallAsync()
    {
        var environment = await BotSiegeTestEnvironment.CreateAsync().ConfigureAwait(false);
        await environment.StartBattleAsync().ConfigureAwait(false);
        foreach (var line in environment.Battle.Field.GateLines)
        {
            await environment.DestroyGateAsync(line[0]).ConfigureAwait(false);
        }

        foreach (var order in environment.Battle.Orders.Where(order => order.IsAttacker).Take(6))
        {
            await environment.PlaceAsync(order.Bot, new Point(175, 203)).ConfigureAwait(false);
        }

        await environment.TickAsync().ConfigureAwait(false);
        return environment;
    }
}
