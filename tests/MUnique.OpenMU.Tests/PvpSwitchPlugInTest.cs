// <copyright file="PvpSwitchPlugInTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.ComponentModel;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.MiniGames;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.PlugIns;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests for the <see cref="PvpSwitchPlugIn"/> and its chat command.
/// </summary>
[TestFixture]
internal class PvpSwitchPlugInTest
{
    /// <summary>
    /// Tests that players and bots can't damage each other while it's off, by no kind of damage, and
    /// that it's possible again when it's switched on.
    /// </summary>
    /// <param name="isBotAttacking">Whether the attacker is a bot.</param>
    /// <param name="isBotAttacked">Whether the defender is a bot.</param>
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async ValueTask NoDamageWhileItIsOffAsync(bool isBotAttacking, bool isBotAttacked)
    {
        var environment = CreateEnvironment();
        var attacker = await AddFighterAsync(environment, "Attacker", isBotAttacking).ConfigureAwait(false);
        var defender = await AddFighterAsync(environment, "Defender", isBotAttacked).ConfigureAwait(false);
        var summon = new Mock<IAttacker>();
        summon.As<IPlayerSurrogate>().Setup(surrogate => surrogate.Owner).Returns(attacker);

        Switch(environment, false);
        Assert.That(await defender.AttackByAsync(attacker, null, false).ConfigureAwait(false), Is.Null);
        await defender.ApplyDamageAsync(attacker, 10).ConfigureAwait(false);
        await defender.ApplyDamageAsync(summon.Object, 10).ConfigureAwait(false);
        await defender.ApplyPoisonDamageAsync(attacker, 10).ConfigureAwait(false);
        await ((IAttackable)defender).ReflectDamageAsync(attacker, 10).ConfigureAwait(false);
        Assert.That(GetLostVitals(defender), Is.Zero);

        Switch(environment, true);
        Assert.That(await defender.AttackByAsync(attacker, null, false).ConfigureAwait(false), Is.Not.Null);
        await defender.ApplyDamageAsync(attacker, 10).ConfigureAwait(false);
        Assert.That(GetLostVitals(defender), Is.GreaterThanOrEqualTo(10));
    }

    /// <summary>
    /// Tests that monsters hit players as usual, except the ones which another player summoned.
    /// </summary>
    [Test]
    public async ValueTask MonstersStillHitAsync()
    {
        var environment = CreateEnvironment();
        var summoner = await AddFighterAsync(environment, "Summoner", false).ConfigureAwait(false);
        var defender = await AddFighterAsync(environment, "Defender", false).ConfigureAwait(false);
        Switch(environment, false);

        await defender.ApplyDamageAsync(CreateMonster(environment, new SummonedMonsterIntelligence(summoner)), 10).ConfigureAwait(false);
        Assert.That(GetLostVitals(defender), Is.Zero);

        await defender.ApplyDamageAsync(CreateMonster(environment, new BasicMonsterIntelligence()), 10).ConfigureAwait(false);
        Assert.That(GetLostVitals(defender), Is.GreaterThanOrEqualTo(10));
    }

    /// <summary>
    /// Tests that the damage which a player does to itself isn't affected.
    /// </summary>
    [Test]
    public async ValueTask OwnDamageIsNotAffectedAsync()
    {
        var environment = CreateEnvironment();
        var player = await AddFighterAsync(environment, "Player", false).ConfigureAwait(false);
        Switch(environment, false);

        await player.ApplyDamageAsync(player, 10).ConfigureAwait(false);

        Assert.That(GetLostVitals(player), Is.GreaterThanOrEqualTo(10));
    }

    /// <summary>
    /// Tests that the opponents of a started guild war can fight while it's off, but not team mates.
    /// </summary>
    [Test]
    public async ValueTask GuildWarIsStillPossibleAsync()
    {
        var environment = CreateEnvironment();
        var attacker = await AddFighterAsync(environment, "Attacker", false).ConfigureAwait(false);
        var opponent = await AddFighterAsync(environment, "Opponent", true).ConfigureAwait(false);
        var teamMate = await AddFighterAsync(environment, "Mate", true).ConfigureAwait(false);
        var score = new GuildWarScore();
        attacker.GuildWarContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.First, attacker) { State = GuildWarState.Started };
        teamMate.GuildWarContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.First, attacker) { State = GuildWarState.Started };
        opponent.GuildWarContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.Second, attacker) { State = GuildWarState.Started };
        Switch(environment, false);

        Assert.That(IsPrevented(environment, attacker, opponent), Is.False);
        Assert.That(IsPrevented(environment, opponent, attacker), Is.False);
        Assert.That(IsPrevented(environment, attacker, teamMate), Is.True);
        await opponent.ApplyDamageAsync(attacker, 10).ConfigureAwait(false);
        Assert.That(GetLostVitals(opponent), Is.GreaterThanOrEqualTo(10));
    }

    /// <summary>
    /// Tests that a started duel is possible while it's off, but nobody else can interfere.
    /// </summary>
    [Test]
    public async ValueTask DuelIsStillPossibleAsync()
    {
        var environment = CreateEnvironment();
        var requester = await AddFighterAsync(environment, "Requester", false).ConfigureAwait(false);
        var opponent = await AddFighterAsync(environment, "Opponent", false).ConfigureAwait(false);
        var bystander = await AddFighterAsync(environment, "Other", false).ConfigureAwait(false);
        var duelRoom = new DuelRoom(new BasicModel.DuelArea { Index = 0 }, requester, opponent) { State = DuelState.DuelStarted };
        requester.DuelRoom = duelRoom;
        opponent.DuelRoom = duelRoom;
        Switch(environment, false);

        Assert.That(IsPrevented(environment, requester, opponent), Is.False);
        Assert.That(IsPrevented(environment, bystander, opponent), Is.True);
    }

    /// <summary>
    /// Tests that an event in which players fight each other is possible while it's off, but no fight in
    /// an event against monsters.
    /// </summary>
    /// <param name="allowsPlayerKilling">Whether the players fight each other in the event.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask MiniGameWithPlayerKillingIsStillPossibleAsync(bool allowsPlayerKilling)
    {
        var environment = CreateEnvironment();
        var attacker = await AddFighterAsync(environment, "Attacker", false).ConfigureAwait(false);
        var defender = await AddFighterAsync(environment, "Defender", false).ConfigureAwait(false);
        await using var miniGame = new TestMiniGameContext(environment, allowsPlayerKilling);
        attacker.CurrentMiniGame = miniGame;
        defender.CurrentMiniGame = miniGame;
        Switch(environment, false);

        Assert.That(IsPrevented(environment, attacker, defender), Is.EqualTo(!allowsPlayerKilling));
    }

    /// <summary>
    /// Tests that players which are on the same side in an event with player killing can't hurt each other.
    /// </summary>
    [Test]
    public async ValueTask AlliesOfMiniGameAreProtectedAsync()
    {
        var environment = CreateEnvironment();
        var attacker = await AddFighterAsync(environment, "Attacker", false).ConfigureAwait(false);
        var defender = await AddFighterAsync(environment, "Defender", false).ConfigureAwait(false);
        await FormPartyAsync(environment, attacker, defender).ConfigureAwait(false);
        await using var miniGame = new TestMiniGameContext(environment, true);
        attacker.CurrentMiniGame = miniGame;
        defender.CurrentMiniGame = miniGame;
        GetPlugIn(environment).Configuration = new PvpSwitchConfiguration { ProtectsAllies = true };
        Assert.That(IsPrevented(environment, attacker, defender), Is.False);

        miniGame.HasAllies = true;

        Assert.That(IsPrevented(environment, attacker, defender), Is.True);
    }

    /// <summary>
    /// Tests that the battle of the castle siege is possible while it's off, but only as long as it runs
    /// and only on its map.
    /// </summary>
    [Test]
    public async ValueTask CastleSiegeIsStillPossibleAsync()
    {
        var environment = BotGuildTestEnvironment.Create(null, typeof(PvpSwitchPlugIn), typeof(CastleSiegePlugIn));
        var attacker = await AddFighterAsync(environment, "Attacker", false).ConfigureAwait(false);
        var defender = await AddFighterAsync(environment, "Defender", true).ConfigureAwait(false);
        var configuration = new BasicModel.CastleSiegeConfiguration { Enabled = true, CastleSiegeMapDefinition = environment.Map.Definition };
        configuration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Ready, DayOfWeek = DayOfWeek.Monday });
        configuration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Start, DayOfWeek = DayOfWeek.Tuesday });
        Mock.Get(environment.Context.Configuration).Setup(gameConfiguration => gameConfiguration.CastleSiegeConfiguration).Returns(configuration);
        var plugIn = environment.Context.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<CastleSiegePlugIn>().Single();
        await plugIn.ExecuteTaskAsync(environment.Context).ConfigureAwait(false);
        var siege = plugIn.GetContext(environment.Context)!;
        siege.PlayerJoinSides[attacker.SelectedCharacter!.Id] = CastleSiegeJoinSide.Attack1;
        siege.PlayerJoinSides[defender.SelectedCharacter!.Id] = CastleSiegeJoinSide.Defense;
        Switch(environment, false);

        siege.CurrentState = CastleSiegeState.Start;
        Assert.That(IsPrevented(environment, attacker, defender), Is.False);

        siege.CurrentState = CastleSiegeState.End;
        Assert.That(IsPrevented(environment, attacker, defender), Is.True);

        siege.CurrentState = CastleSiegeState.Start;
        var otherMap = await environment.GetMapAsync(1).ConfigureAwait(false);
        await environment.MoveToMapAsync(attacker, otherMap).ConfigureAwait(false);
        await environment.MoveToMapAsync(defender, otherMap).ConfigureAwait(false);
        Assert.That(IsPrevented(environment, attacker, defender), Is.True);
    }

    /// <summary>
    /// Tests that a bot doesn't look for a fight which has no effect.
    /// </summary>
    [Test]
    public async ValueTask BotDoesNotAttackOutlawsWhileItIsOffAsync()
    {
        var environment = CreateEnvironment();
        var bot = await environment.AddBotAsync("Bot", 200).ConfigureAwait(false);
        var outlaw = await environment.AddHumanAsync("Outlaw").ConfigureAwait(false);
        outlaw.SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;

        Assert.That(BotPvpRules.IsLegalPvpTarget(bot, outlaw), Is.True);
        Switch(environment, false);
        Assert.That(BotPvpRules.IsLegalPvpTarget(bot, outlaw), Is.False);
    }

    /// <summary>
    /// Tests that the members of a party can't damage each other while the allies are protected, and
    /// that it makes no difference for others.
    /// </summary>
    /// <param name="isProtected">Whether the allies are protected.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask PartyMembersAreProtectedAsync(bool isProtected)
    {
        var environment = CreateEnvironment();
        var player = await AddFighterAsync(environment, "Player", false).ConfigureAwait(false);
        var teamMate = await AddFighterAsync(environment, "Mate", true).ConfigureAwait(false);
        var stranger = await AddFighterAsync(environment, "Stranger", true).ConfigureAwait(false);
        await FormPartyAsync(environment, player, teamMate).ConfigureAwait(false);
        GetPlugIn(environment).Configuration = new PvpSwitchConfiguration { ProtectsAllies = isProtected };

        await teamMate.ApplyDamageAsync(player, 10).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(GetLostVitals(teamMate), isProtected ? Is.Zero : Is.GreaterThanOrEqualTo(10));
            Assert.That(IsPrevented(environment, teamMate, player), Is.EqualTo(isProtected));
            Assert.That(IsPrevented(environment, player, stranger), Is.False);
        });
    }

    /// <summary>
    /// Tests that a duel between two members of a party is possible while the allies are protected.
    /// </summary>
    [Test]
    public async ValueTask ProtectedPartyMembersCanDuelAsync()
    {
        var environment = CreateEnvironment();
        var requester = await AddFighterAsync(environment, "Requester", false).ConfigureAwait(false);
        var opponent = await AddFighterAsync(environment, "Opponent", false).ConfigureAwait(false);
        await FormPartyAsync(environment, requester, opponent).ConfigureAwait(false);
        GetPlugIn(environment).Configuration = new PvpSwitchConfiguration { ProtectsAllies = true };
        Assert.That(IsPrevented(environment, requester, opponent), Is.True);

        var duelRoom = new DuelRoom(new BasicModel.DuelArea { Index = 0 }, requester, opponent) { State = DuelState.DuelStarted };
        requester.DuelRoom = duelRoom;
        opponent.DuelRoom = duelRoom;

        Assert.That(IsPrevented(environment, requester, opponent), Is.False);
    }

    /// <summary>
    /// Tests that the members of the guilds of an alliance are protected from each other as soon as the
    /// alliance is known, and no longer after a guild left it, but not the members of other guilds.
    /// </summary>
    [Test]
    public async ValueTask AllianceIsProtectedAsync()
    {
        var environment = CreateEnvironment();
        var player = await environment.AddHumanGuildMasterAsync("First", "FirstG").ConfigureAwait(false);
        var ally = await environment.AddHumanGuildMasterAsync("Friend", "FriendG").ConfigureAwait(false);
        var enemy = await environment.AddHumanGuildMasterAsync("Enemy", "EnemyG").ConfigureAwait(false);
        var plugIn = GetPlugIn(environment);
        plugIn.Configuration = new PvpSwitchConfiguration { ProtectsAllies = true };
        await environment.GuildServer.CreateAllianceAsync(player.GuildStatus!.GuildId, ally.GuildStatus!.GuildId).ConfigureAwait(false);
        Assert.That(IsPrevented(environment, player, ally), Is.False);

        await plugIn.ExecuteTaskAsync(environment.Context).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(IsPrevented(environment, player, ally), Is.True);
            Assert.That(IsPrevented(environment, ally, player), Is.True);
            Assert.That(IsPrevented(environment, player, enemy), Is.False);
            Assert.That(IsPrevented(environment, enemy, ally), Is.False);
        });

        await environment.GuildServer.RemoveAllianceAsync(ally.GuildStatus!.GuildId).ConfigureAwait(false);
        await plugIn.UpdateAlliancesAsync(environment.Context).ConfigureAwait(false);
        Assert.That(IsPrevented(environment, player, ally), Is.False);
    }

    /// <summary>
    /// Tests that the members of one guild are protected from each other without an alliance.
    /// </summary>
    [Test]
    public async ValueTask GuildIsProtectedAsync()
    {
        var environment = CreateEnvironment();
        var master = await environment.AddHumanGuildMasterAsync("First", "FirstG").ConfigureAwait(false);
        var member = await AddFighterAsync(environment, "Member", true).ConfigureAwait(false);
        member.GuildStatus = new GuildMemberStatus(master.GuildStatus!.GuildId, GuildPosition.NormalMember);
        Assert.That(IsPrevented(environment, master, member), Is.False);

        GetPlugIn(environment).Configuration = new PvpSwitchConfiguration { ProtectsAllies = true };

        Assert.That(IsPrevented(environment, master, member), Is.True);
    }

    /// <summary>
    /// Tests that a bot forgives a member of its own party, but strikes back when it's hit by others.
    /// </summary>
    [Test]
    public async ValueTask BotForgivesItsPartyAsync()
    {
        var environment = CreateEnvironment();
        var player = await AddFighterAsync(environment, "Player", false).ConfigureAwait(false);
        var bot = (OfflinePlayer)await AddFighterAsync(environment, "Mate", true).ConfigureAwait(false);
        bot.RegisterAggressor(player);
        player.SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;
        Assert.That(BotPvpRules.IsLegalPvpTarget(bot, player), Is.True);

        await FormPartyAsync(environment, player, bot).ConfigureAwait(false);

        Assert.That(BotPvpRules.IsLegalPvpTarget(bot, player), Is.False);
    }

    /// <summary>
    /// Tests that a normal player can switch it, and that the state is stored for the next start.
    /// </summary>
    [Test]
    public async ValueTask CommandSwitchesAndStoresItAsync()
    {
        var environment = CreateEnvironment();
        var player = await environment.AddHumanAsync("Player").ConfigureAwait(false);
        using (var context = environment.Context.PersistenceContextProvider.CreateNewContext())
        {
            var gameConfiguration = context.CreateNew<GameConfiguration>();
            var row = context.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(PvpSwitchPlugIn).GUID;
            row.IsActive = true;
            gameConfiguration.PlugInConfigurations.Add(row);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var command = new PvpChatCommandPlugIn();
        await command.HandleCommandAsync(player, "/pvp off").ConfigureAwait(false);
        await AssertStateAsync(environment, false).ConfigureAwait(false);
        await command.HandleCommandAsync(player, "/pvp").ConfigureAwait(false);
        await AssertStateAsync(environment, false).ConfigureAwait(false);
        await command.HandleCommandAsync(player, "/pvp on").ConfigureAwait(false);
        await AssertStateAsync(environment, true).ConfigureAwait(false);
        await command.HandleCommandAsync(player, "/pvp status").ConfigureAwait(false);
        await AssertStateAsync(environment, true).ConfigureAwait(false);
    }

    private static async ValueTask AssertStateAsync(BotGuildTestEnvironment environment, bool isEnabled)
    {
        using var context = environment.Context.PersistenceContextProvider.CreateNewContext();
        var row = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single().PlugInConfigurations.Single();
        var restarted = new PvpSwitchPlugIn { Configuration = row.GetConfiguration<PvpSwitchConfiguration>(null) };
        Assert.Multiple(() =>
        {
            Assert.That(GetPlugIn(environment).IsPvpEnabled, Is.EqualTo(isEnabled));
            Assert.That(restarted.IsPvpEnabled, Is.EqualTo(isEnabled));
        });
    }

    private static async ValueTask FormPartyAsync(BotGuildTestEnvironment environment, params Player[] members)
    {
        var party = environment.Context.PartyManager.CreateParty();
        foreach (var member in members)
        {
            await party.AddAsync(member).ConfigureAwait(false);
        }
    }

    private static BotGuildTestEnvironment CreateEnvironment() => BotGuildTestEnvironment.Create(null, typeof(PvpSwitchPlugIn));

    private static PvpSwitchPlugIn GetPlugIn(BotGuildTestEnvironment environment) => environment.Context.FeaturePlugIns.GetPlugIn<PvpSwitchPlugIn>()!;

    private static void Switch(BotGuildTestEnvironment environment, bool isEnabled)
        => GetPlugIn(environment).Configuration = new PvpSwitchConfiguration { IsPvpEnabled = isEnabled };

    private static bool IsPrevented(BotGuildTestEnvironment environment, Player attacker, Player defender)
    {
        var eventArgs = new CancelEventArgs();
        environment.Context.PlugInManager.GetPlugInPoint<IPlayerAttackRestrictionPlugIn>()!.CheckAttack(attacker, defender, eventArgs);
        return eventArgs.Cancel;
    }

    private static async ValueTask<Player> AddFighterAsync(BotGuildTestEnvironment environment, string name, bool isBot)
    {
        Player player = isBot
            ? await environment.AddBotAsync(name, 200).ConfigureAwait(false)
            : await environment.AddHumanAsync(name).ConfigureAwait(false);
        player.Attributes![Stats.CurrentHealth] = player.Attributes[Stats.MaximumHealth];
        player.Attributes[Stats.CurrentShield] = player.Attributes[Stats.MaximumShield];
        return player;
    }

    private static float GetLostVitals(Player player)
        => player.Attributes![Stats.MaximumHealth] - player.Attributes[Stats.CurrentHealth]
           + player.Attributes[Stats.MaximumShield] - player.Attributes[Stats.CurrentShield];

    private static Monster CreateMonster(BotGuildTestEnvironment environment, INpcIntelligence intelligence)
    {
        var definition = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 1, ObjectKind = NpcObjectKind.Monster };
        definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 100 });
        return new Monster(
            new BasicModel.MonsterSpawnArea { MonsterDefinition = definition, GameMap = environment.Map.Definition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 },
            definition,
            environment.Map,
            NullDropGenerator.Instance,
            intelligence,
            environment.Context.PlugInManager,
            environment.Context.PathFinderPool);
    }

    /// <summary>
    /// A mini game for the test.
    /// </summary>
    private sealed class TestMiniGameContext : MiniGameContext
    {
        public TestMiniGameContext(BotGuildTestEnvironment environment, bool allowsPlayerKilling)
            : base(new MiniGameMapKey(0, 0, string.Empty), CreateDefinition(environment), environment.Context, CreateMapInitializer())
        {
            this.AllowPlayerKilling = allowsPlayerKilling;
        }

        /// <inheritdoc />
        public override bool AllowPlayerKilling { get; }

        public bool HasAllies { get; set; }

        /// <inheritdoc />
        internal override bool AreAllies(Player first, Player second) => this.HasAllies;

        private static MiniGameDefinition CreateDefinition(BotGuildTestEnvironment environment)
            => new BasicModel.MiniGameDefinition
            {
                Entrance = new BasicModel.ExitGate { Map = environment.Map.Definition },
                EnterDuration = TimeSpan.FromHours(1),
            };

        private static IMapInitializer CreateMapInitializer()
        {
            var initializer = new Mock<IMapInitializer>();
            initializer.Setup(value => value.CreateGameMap(It.IsAny<GameMapDefinition>()))
                .Returns<GameMapDefinition>(map => new GameMap(map, TimeSpan.FromMinutes(1), 16));
            return initializer.Object;
        }
    }
}
