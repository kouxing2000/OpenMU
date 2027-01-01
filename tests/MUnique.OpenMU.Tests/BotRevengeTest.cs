// <copyright file="BotRevengeTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Tests the way of a bot back to the player who killed it.
/// </summary>
[TestFixture]
internal class BotRevengeTest
{
    private const uint KillerGuild = 1001;
    private const uint BotGuild = 1002;

    private static readonly Point LowerFloor = new(12, 12);
    private static readonly Point UpperFloor = new(203, 203);

    /// <summary>
    /// Tests that a bot which came back to life on another floor or another map warps to the place of its death.
    /// </summary>
    /// <param name="isOnOtherMap">Whether the bot respawned on another map.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask WarpsBackToThePlaceOfTheDeathAsync(bool isOnOtherMap)
    {
        var (bot, killer, tower) = await CreateAsync().ConfigureAwait(false);
        killer.Position = UpperFloor;
        Kill(bot, killer, UpperFloor, tower);
        var map = isOnOtherMap ? BotMapFloorTest.CreateOpenMap(31) : tower;
        bot.SetCurrentMapSilently(map);
        bot.Position = LowerFloor;

        Assert.That(await new BotNavigator(bot).TryRevengeAsync(map, false, CancellationToken.None).ConfigureAwait(false), Is.True);

        Assert.That(bot.SelectedCharacter!.CurrentMap, Is.SameAs(tower.Definition));
        Assert.That(bot.SelectedCharacter.PositionX, Is.InRange(200, 205));
        Assert.That(bot.SelectedCharacter.PositionY, Is.InRange(200, 205));
        Assert.That(bot.GetRunningRevenge(), Is.Not.Null);
    }

    /// <summary>
    /// Tests that a bot attacks its killer when it meets him, even if he belongs to a rival guild, whom it wouldn't
    /// attack without a reason.
    /// </summary>
    [Test]
    public async ValueTask AttacksTheKillerAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        var bot = await environment.AddBotAsync("Rival", 200).ConfigureAwait(false);
        var killer = await environment.AddHumanAsync("Hero").ConfigureAwait(false);
        bot.GuildStatus = new GuildMemberStatus(BotGuild, GuildPosition.NormalMember);
        killer.GuildStatus = new GuildMemberStatus(KillerGuild, GuildPosition.NormalMember);
        environment.Context.UpdateGuildHostility(KillerGuild, [KillerGuild], BotGuild, [BotGuild], true);
        Assert.That(BotPvpRules.IsLegalPvpTarget(bot, killer), Is.False);
        Kill(bot, killer, bot.Position, bot.CurrentMap!);

        Assert.That(await new BotNavigator(bot).TryRevengeAsync(bot.CurrentMap!, false, CancellationToken.None).ConfigureAwait(false), Is.True);

        Assert.That(BotPvpRules.IsLegalPvpTarget(bot, killer), Is.True);
        Assert.That(bot.RecentAggressor, Is.SameAs(killer));
        Assert.That(bot.GetRunningRevenge(), Is.Not.Null, "It goes on until one of them is dead.");
    }

    /// <summary>
    /// Tests that a bot respects a killer whom the rules of the game protect.
    /// </summary>
    [Test]
    public async ValueTask LeavesAProtectedKillerAloneAsync()
    {
        var (bot, killer, tower) = await CreateAsync().ConfigureAwait(false);
        killer.Position = new Point(14, 14);
        Kill(bot, killer, LowerFloor, tower);

        Assert.That(await new BotNavigator(bot).TryRevengeAsync(tower, false, CancellationToken.None).ConfigureAwait(false), Is.False);

        Assert.That(bot.RecentAggressor, Is.Null);
        Assert.That(bot.GetRunningRevenge(), Is.Null);
    }

    /// <summary>
    /// Tests that a bot searches for its killer around the place of its death, and gives up after a while.
    /// </summary>
    [Test]
    public async ValueTask SearchesForTheKillerAsync()
    {
        var (bot, killer, _) = await CreateAsync().ConfigureAwait(false);
        var map = BotMapFloorTest.CreateOpenMap(32);
        bot.SetCurrentMapSilently(map);
        killer.SetCurrentMapSilently(map);
        bot.Position = new Point(100, 100);
        killer.Position = new Point(200, 200);
        Kill(bot, killer, bot.Position, map);
        var navigator = new BotNavigator(bot);

        var places = new HashSet<Point>();
        for (var i = 0; i < 20 && await navigator.TryRevengeAsync(map, false, CancellationToken.None).ConfigureAwait(false); i++)
        {
            Assert.That(navigator.Destination, Is.Not.Null);
            places.Add(navigator.Destination!.Value);
            await bot.StopWalkingAsync().ConfigureAwait(false);
            bot.Position = navigator.Destination.Value;
        }

        Assert.That(places, Has.Count.InRange(3, 4));
        Assert.That(places.Select(place => place.EuclideanDistanceTo(new Point(100, 100))), Is.All.InRange(6, 20));
        Assert.That(bot.GetRunningRevenge(), Is.Null);
    }

    /// <summary>
    /// Tests that the revenge ends when the killer died or left.
    /// </summary>
    /// <param name="reason">Why the killer isn't there.</param>
    [TestCase("dead")]
    [TestCase("other map")]
    [TestCase("disconnected")]
    [TestCase("character selection")]
    public async ValueTask EndsWithoutTheKillerAsync(string reason)
    {
        var (bot, killer, tower) = await CreateAsync().ConfigureAwait(false);
        Kill(bot, killer, LowerFloor, tower);
        Assert.That(bot.GetRunningRevenge(), Is.Not.Null);

        switch (reason)
        {
            case "dead":
                killer.IsAlive = false;
                break;
            case "other map":
                killer.SetCurrentMapSilently(BotMapFloorTest.CreateOpenMap(33));
                break;
            case "disconnected":
                await killer.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false);
                break;
            default:
                await killer.SetSelectedCharacterAsync(null).ConfigureAwait(false);
                break;
        }

        Assert.That(bot.GetRunningRevenge(), Is.Null);
    }

    /// <summary>
    /// Tests that a bot comes back three times, and gives up when the same player kills it once more.
    /// </summary>
    [Test]
    public async ValueTask GivesUpAfterTooManyDeathsAsync()
    {
        var (bot, killer, tower) = await CreateAsync().ConfigureAwait(false);

        var comesBack = new List<bool>();
        for (var i = 0; i < 5; i++)
        {
            Kill(bot, killer, LowerFloor, tower);
            comesBack.Add(bot.GetRunningRevenge() is not null);
        }

        Assert.That(comesBack, Is.EqualTo(new[] { true, true, true, false, false }));
    }

    private static void Kill(OfflinePlayer bot, Player killer, Point place, GameMap map)
    {
        bot.SetCurrentMapSilently(map);
        bot.Position = place;
        bot.RegisterDeathByPlayer(killer);
        bot.ArmRevengeAfterRespawn();
    }

    /// <summary>
    /// Creates a bot and a player who stand on the lower floor of a map with two floors, see <see cref="BotMapFloorTest"/>.
    /// </summary>
    private static async ValueTask<(OfflinePlayer Bot, Player Killer, GameMap Tower)> CreateAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await BotMapFloorTest.CreateHunterAsync(gameContext).ConfigureAwait(false);
        var killer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var (definition, _, _) = BotMapFloorTest.AddTwoFloorMap(gameContext, 30);
        var tower = new GameMap(definition, TimeSpan.FromMinutes(1), 8);
        foreach (var player in new[] { bot, killer })
        {
            player.SetCurrentMapSilently(tower);
            player.Position = LowerFloor;
            player.IsAlive = true;
        }

        return (bot, killer, tower);
    }
}
