// <copyright file="BotPopulationTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Network.Packets.ServerToClient;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests for the <see cref="BotPopulation"/>: bots are only in the game where somebody meets or needs them.
/// </summary>
[TestFixture]
internal class BotPopulationTest
{
    private const short Lorencia = 0;
    private const short Devias = 2;
    private const uint GuildId = 7;

    private static readonly Point DeviasWilderness = new(160, 60);

    private static readonly DateTime Start = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests that nobody but the guild masters is in the game while nobody plays, or just stands in a town for a moment.
    /// </summary>
    [Test]
    public async ValueTask OnlyGuildMastersAreThereWithoutPlayersAsync()
    {
        await using var world = await World.CreateAsync(60, 2).ConfigureAwait(false);
        Assert.That(world.Manager.BotCount, Is.EqualTo(0));

        Assert.That(await world.Population.BringPermanentBotsAsync(Start).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(world.Manager.Bots.Single().Name, Is.EqualTo(world.Members[0]));

        world.Now += TimeSpan.FromMinutes(10);
        await world.Scenario.GameContext.RemovePlayerAsync(world.Scenario.Player).ConfigureAwait(false);
        await world.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(world.Manager.Bots.Select(bot => bot.Name), Is.EqualTo(new[] { world.Members[0] }));
    }

    /// <summary>
    /// Tests that bots with suitable levels come to the map of the player, a few at a time, and that they leave the game
    /// some time after the player went to another map, where others come instead.
    /// </summary>
    [Test]
    public async ValueTask BotsFollowThePlayerFromMapToMapAsync()
    {
        await using var world = await World.CreateAsync(60).ConfigureAwait(false);
        await world.WarpAsync(Devias, DeviasWilderness).ConfigureAwait(false);
        await world.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(world.Manager.BotCount, Is.EqualTo(0), "The player could just pass through.");

        world.Scenario.ClearSentPackets();
        await world.UpdateAsync(2).ConfigureAwait(false);
        Assert.That(world.Manager.BotCount, Is.EqualTo(2), "They don't come all at once.");
        Assert.That(world.Scenario.GetSentPackets(ServerMessage.HeaderType, ServerMessage.Code), Is.Empty, "The player doesn't want to read about each of them.");
        await world.UpdateAsync(6).ConfigureAwait(false);
        var guests = world.Manager.Bots.ToList();
        Assert.That(guests, Has.Count.EqualTo(world.Settings.BotsPerPlayerMap));
        Assert.That(guests.Select(bot => bot.CurrentMap?.Definition.Number), Has.All.EqualTo(Devias));
        Assert.That(guests.Select(bot => bot.Level), Has.All.InRange(20, 100));

        await world.WarpAsync(Lorencia, new Point(135, 125)).ConfigureAwait(false);
        await world.UpdateAsync(8).ConfigureAwait(false);
        Assert.That(world.Manager.Bots, Is.SupersetOf(guests), "The player could come back.");
        Assert.That(world.CountBotsOn(Lorencia), Is.GreaterThanOrEqualTo(world.Settings.BotsPerPlayerMap));

        world.Now += BotPopulation.LeaveDelay;
        await world.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(world.Manager.Bots.Intersect(guests).Where(bot => bot.CurrentMap?.Definition.Number == Devias), Is.Empty);
        Assert.That(world.CountBotsOn(Lorencia), Is.GreaterThanOrEqualTo(world.Settings.BotsPerPlayerMap));
    }

    /// <summary>
    /// Tests that the bots which left the game don't stay in the memory, because hundreds of them come and go in a day.
    /// </summary>
    [Test]
    public async ValueTask BotsWhichLeftAreForgottenAsync()
    {
        await using var world = await World.CreateAsync(60).ConfigureAwait(false);
        await world.WarpAsync(Devias, DeviasWilderness).ConfigureAwait(false);
        await world.UpdateAsync(8).ConfigureAwait(false);
        var guests = GetReferences(world);
        Assert.That(guests, Has.Count.EqualTo(world.Settings.BotsPerPlayerMap));

        await world.WarpAsync(Lorencia, new Point(135, 125)).ConfigureAwait(false);
        await world.UpdateAsync(8).ConfigureAwait(false);
        world.Now += BotPopulation.LeaveDelay;
        await world.UpdateAsync(5).ConfigureAwait(false);

        // What still runs in the background may need them for a moment.
        for (var i = 0; i < 50 && CountAlive(guests) > 0; i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.That(CountAlive(guests), Is.EqualTo(0));

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<WeakReference> GetReferences(World world) => world.Manager.Bots.Select(bot => new WeakReference(bot)).ToList();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CountAlive(List<WeakReference> references) => references.Count(reference => reference.IsAlive);
    }

    /// <summary>
    /// Tests that a bot which left the game comes back as it was, at the place where it left.
    /// </summary>
    [Test]
    public async ValueTask BotKeepsWhatItEarnedAsync()
    {
        await using var world = await World.CreateAsync(60).ConfigureAwait(false);
        await world.WarpAsync(Devias, DeviasWilderness).ConfigureAwait(false);
        await world.UpdateAsync(4).ConfigureAwait(false);
        var guest = world.Manager.Bots.First();
        var key = (guest.Account!.LoginName, guest.SelectedCharacter!.CharacterSlot);
        guest.TryAddMoney(12_345);
        var money = guest.Money;

        await world.Manager.StopBotAsync(guest, "test").ConfigureAwait(false);
        Assert.That(world.Manager.Find(key.LoginName, key.CharacterSlot), Is.Null);
        Assert.That(await world.Scenario.GameContext.GetPlayersAsync().ConfigureAwait(false), Has.None.SameAs(guest));

        await world.Population.BringByNameAsync(world.Population.Roster.Single(entry => (entry.LoginName, entry.Slot) == key).Name).ConfigureAwait(false);
        var returned = world.Manager.Find(key.LoginName, key.CharacterSlot);
        Assert.That(returned?.Money, Is.EqualTo(money));
        Assert.That(returned!.CurrentMap?.Definition.Number, Is.EqualTo(Devias));
    }

    /// <summary>
    /// Tests that the team of a player is also chosen among the bots which aren't in the game, that it appears next to the
    /// player, and that it stays although the player goes to other maps.
    /// </summary>
    [Test]
    public async ValueTask TeamComesIntoTheGameAsync()
    {
        await using var world = await World.CreateAsync(60).ConfigureAwait(false);
        world.Settings.BotsPerPlayerMap = 0;
        await world.WarpAsync(Devias, DeviasWilderness).ConfigureAwait(false);

        var player = world.Scenario.Player;
        var team = await BotTeamHandler.FormAsync(player, 3).ConfigureAwait(false);
        Assert.That(team.Members, Has.Count.EqualTo(3));
        Assert.That(team.Members, Is.EquivalentTo(world.Manager.Bots));
        Assert.That(team.Members.Count(BotBuild.IsSupportElf), Is.EqualTo(1));
        Assert.That(team.Members.Select(bot => Math.Abs(bot.Level - player.Level)), Has.All.LessThanOrEqualTo(30));
        Assert.That(team.Members.Select(bot => bot.CurrentMap), Has.All.SameAs(player.CurrentMap));
        Assert.That(team.Members.Select(bot => bot.GetDistanceTo(player)), Has.All.LessThan(10));

        await world.WarpAsync(Lorencia, new Point(135, 125)).ConfigureAwait(false);
        world.Now += 2 * BotPopulation.LeaveDelay;
        await world.UpdateAsync(3).ConfigureAwait(false);
        Assert.That(world.Manager.Bots, Is.EquivalentTo(team.Members));
    }

    /// <summary>
    /// Tests that the wanted number of members of a guild comes, the most suitable ones first, and that the
    /// ones which already are there count.
    /// </summary>
    [Test]
    public async ValueTask GuildMembersComeWhenNeededAsync()
    {
        await using var world = await World.CreateAsync(60, 10).ConfigureAwait(false);
        await world.Population.BringPermanentBotsAsync(Start).ConfigureAwait(false);
        Assert.That(await world.Population.GetGuildLevelsAsync(GuildId).ConfigureAwait(false), Has.Count.EqualTo(10), "The ones which aren't in the game count as well.");

        Assert.That(await world.Population.BringGuildMembersAsync([GuildId], 4, entry => -entry.Level).ConfigureAwait(false), Is.InRange(3, 4));
        Assert.That(await world.Population.BringGuildMembersAsync([GuildId], 4, entry => -entry.Level).ConfigureAwait(false), Is.EqualTo(0));
        var strongest = world.Population.Roster.Where(entry => world.Members.Contains(entry.Name)).OrderByDescending(entry => entry.Level).Take(4).Select(entry => entry.Name);
        Assert.That(world.Manager.Bots.Select(bot => bot.Name), Is.SupersetOf(strongest));

        Assert.That(await world.Population.BringGuildMembersAsync([GuildId], 50, entry => -entry.Level).ConfigureAwait(false), Is.InRange(5, 6));
        Assert.That(world.Manager.Bots.Select(bot => bot.Name), Is.EquivalentTo(world.Members));
    }

    /// <summary>
    /// Tests that the bots come much faster when the player calls them, and only up to the limit.
    /// </summary>
    [Test]
    public async ValueTask ManyBotsComeToACallAsync()
    {
        await using var world = await World.CreateAsync(60).ConfigureAwait(false);
        world.Settings.BotsPerGathering = 20;
        await world.WarpAsync(Devias, DeviasWilderness).ConfigureAwait(false);
        Assert.That(world.Population.GetExpectedArrivals(world.Settings.BotsPerGathering), Is.EqualTo(20));

        await world.UpdateAsync(4, world.Scenario.Player).ConfigureAwait(false);
        Assert.That(world.Manager.BotCount, Is.EqualTo(20));
        Assert.That(world.Population.GetExpectedArrivals(world.Settings.BotsPerGathering), Is.EqualTo(0));
    }

    /// <summary>
    /// Tests that a player with a low level doesn't meet much stronger bots, that nobody visits a map which is too easy,
    /// and that rivals and others take turns.
    /// </summary>
    [Test]
    public async ValueTask GuestsSuitThePlayerAsync()
    {
        await using var world = await World.CreateAsync(60).ConfigureAwait(false);
        await world.WarpAsync(Devias, DeviasWilderness).ConfigureAwait(false);
        var place = BotPlace.Create(world.Scenario.Player.CurrentMap!, world.Scenario.Player.Position);
        var absent = Enumerable.Range(1, 400)
            .Select(level => (new BotRosterEntry("bot", 0, $"Bot{level}") { Level = level, MapNumber = level % 10 == 0 ? Devias : Lorencia, Position = DeviasWilderness }, level % 2 == 0 ? BotCamp.Enemy : (BotCamp?)null))
            .ToList();

        var guests = BotGuestPicker.Pick(absent, place, 60, BotCamp.Ally, 0, 0, 20);
        Assert.That(guests, Has.Count.EqualTo(20));
        Assert.That(guests.Select(guest => guest.Level), Has.All.InRange(1, 96));
        Assert.That(guests.Count(guest => guest.Level % 2 == 0), Is.EqualTo(10));

        var all = BotGuestPicker.Pick(absent, place, 400, BotCamp.Ally, 0, 0, 1000);
        Assert.That(all.Where(guest => guest.MapNumber != Devias).Select(guest => guest.Level), Has.All.LessThan(350));
        Assert.That(all.Where(guest => guest.MapNumber == Devias), Has.Exactly(40).Items);
    }

    /// <summary>
    /// A world with bots which aren't in the game.
    /// </summary>
    private sealed class World : IAsyncDisposable
    {
        private World(QuestScenario scenario, BotConfiguration settings, List<string> members)
        {
            this.Scenario = scenario;
            this.Settings = settings;
            this.Members = members;
            this.Population = BotFeaturePlugIn.GetPopulation(scenario.GameContext)!;

            // The scenario runs without the periodic tasks, like a server which shuts down.
            this.Population.IsShuttingDown = () => false;
        }

        public QuestScenario Scenario { get; }

        public BotConfiguration Settings { get; }

        public BotManager Manager => this.Population.Manager;

        public BotPopulation Population { get; }

        /// <summary>
        /// Gets the names of the members of the guild. The first one is the master.
        /// </summary>
        public List<string> Members { get; }

        public DateTime Now { get; set; } = Start;

        /// <summary>
        /// Creates the world.
        /// </summary>
        /// <param name="level">The level of the player.</param>
        /// <param name="guildSize">The number of bots in a guild.</param>
        public static async ValueTask<World> CreateAsync(short level, int guildSize = 0)
        {
            var guildServer = new Mock<IGuildServer>();
            var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, level, guildServer: guildServer.Object).ConfigureAwait(false);
            var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
            var characters = await generator.EnsureCompanionsAsync(200, 20).ConfigureAwait(false);

            var members = new List<string>();
            using (var context = scenario.GameContext.PersistenceContextProvider.CreateNewPlayerContext(scenario.Configuration))
            {
                foreach (var loginName in characters.Select(character => character.LoginName).Distinct().Take((guildSize + 2) / 3))
                {
                    var account = await context.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
                    foreach (var character in account!.Characters.Take(guildSize - members.Count))
                    {
                        guildServer.Setup(server => server.GetGuildPositionAsync(character.Id)).ReturnsAsync(members.Count == 0 ? GuildPosition.GuildMaster : GuildPosition.NormalMember);
                        members.Add(character.Name);
                    }
                }
            }

            guildServer.Setup(server => server.GetGuildListAsync(GuildId)).ReturnsAsync(members.Select(name => new GuildListEntry { PlayerName = name }).ToImmutableList());
            var settings = new BotConfiguration { Enabled = true, PopulationOnDemand = true, BotsPerPlayerMap = 6 };
            scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = settings;
            var world = new World(scenario, settings, members);
            await world.Population.LoadAsync(characters.Select(character => character.LoginName), 5, Start).ConfigureAwait(false);
            Assert.That(world.Population.Roster, Has.Count.EqualTo(characters.Count));
            return world;
        }

        /// <summary>
        /// Lets seconds pass.
        /// </summary>
        /// <param name="seconds">The number of seconds.</param>
        /// <param name="caller">The player who called the bots.</param>
        public async ValueTask UpdateAsync(int seconds, Player? caller = null)
        {
            for (var i = 0; i < seconds; i++)
            {
                await this.Population.UpdateAsync(this.Settings, caller, this.Now).ConfigureAwait(false);
                this.Now += TimeSpan.FromSeconds(1);
            }
        }

        /// <summary>
        /// Lets the player go to another map.
        /// </summary>
        /// <param name="mapNumber">The number of the map.</param>
        /// <param name="position">The position.</param>
        public ValueTask WarpAsync(short mapNumber, Point position)
            => this.Scenario.WarpToAsync(this.Scenario.Configuration.Maps.Single(map => map is { Number: var number, Discriminator: 0 } && number == mapNumber), position.X, position.Y);

        /// <summary>
        /// Gets the number of bots on a map.
        /// </summary>
        /// <param name="mapNumber">The number of the map.</param>
        public int CountBotsOn(short mapNumber) => this.Manager.Bots.Count(bot => bot.CurrentMap?.Definition.Number == mapNumber);

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await this.Manager.StopAllAsync().ConfigureAwait(false);
            await this.Scenario.DisposeAsync().ConfigureAwait(false);
        }
    }
}
