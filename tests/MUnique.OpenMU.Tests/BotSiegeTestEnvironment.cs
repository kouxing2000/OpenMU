// <copyright file="BotSiegeTestEnvironment.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.CastleSiege.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.Persistence.Initialization;
using MUnique.OpenMU.Persistence.Initialization.VersionSeasonSix.Events;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// A game server with bots in two alliances and the castle siege of season 6, with the terrain, the gates
/// and the schedule of the original game.
/// </summary>
internal sealed class BotSiegeTestEnvironment
{
    /// <summary>
    /// The start of the tests, a Friday on which the weekly schedule is in the state <see cref="CastleSiegeState.Notify"/>.
    /// </summary>
    internal static readonly DateTime StartUtc = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    private BotSiegeTestEnvironment(BotGuildTestEnvironment guilds, ManualTime time, CastleSiegePlugIn plugIn, List<OfflinePlayer> bots, Player host)
    {
        this.Guilds = guilds;
        this.Time = time;
        this.PlugIn = plugIn;
        this.Bots = bots;
        this.Host = host;
        guilds.Context.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = this.Settings;
        this.Handler = BotFeaturePlugIn.GetSiegeHandler(guilds.Context)!;
    }

    /// <summary>
    /// Gets the environment with the guilds.
    /// </summary>
    public BotGuildTestEnvironment Guilds { get; }

    /// <summary>
    /// Gets the time of the castle siege.
    /// </summary>
    public ManualTime Time { get; }

    /// <summary>
    /// Gets the current time.
    /// </summary>
    public DateTime Now => this.Time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Gets the plugin of the castle siege.
    /// </summary>
    public CastleSiegePlugIn PlugIn { get; }

    /// <summary>
    /// Gets the bots.
    /// </summary>
    public List<OfflinePlayer> Bots { get; }

    /// <summary>
    /// Gets the player, who leads the ally camp.
    /// </summary>
    public Player Host { get; }

    /// <summary>
    /// Gets the tested handler.
    /// </summary>
    public BotSiegeHandler Handler { get; }

    /// <summary>
    /// Gets the settings.
    /// </summary>
    public BotConfiguration Settings { get; } = new() { Enabled = true };

    /// <summary>
    /// Gets the castle siege context.
    /// </summary>
    public CastleSiegeContext Siege => this.PlugIn.GetContext(this.Guilds.Context)!;

    /// <summary>
    /// Gets the siege which is going on.
    /// </summary>
    public BotSiege Battle => this.Handler.Siege!;

    /// <summary>
    /// Creates the environment.
    /// </summary>
    /// <param name="botCount">The number of bots.</param>
    /// <param name="isHostGuildMaster">Whether the player is a guild master already; otherwise, it has no guild.</param>
    /// <returns>The environment.</returns>
    public static async ValueTask<BotSiegeTestEnvironment> CreateAsync(int botCount = 60, bool isHostGuildMaster = true)
    {
        var guilds = BotGuildTestEnvironment.Create(null, typeof(BotFeaturePlugIn));
        var time = new ManualTime(StartUtc);
        await AddCastleSiegeAsync(guilds.Context).ConfigureAwait(false);
        var plugIn = RegisterPlugIn(guilds.Context, time);
        var bots = await guilds.AddBotsAsync(botCount, 100, 300).ConfigureAwait(false);
        var host = isHostGuildMaster
            ? await guilds.AddHumanGuildMasterAsync("Hero", "Heroes").ConfigureAwait(false)
            : await guilds.AddHumanAsync("Hero").ConfigureAwait(false);
        await guilds.UpdateGuildsAsync().ConfigureAwait(false);

        var environment = new BotSiegeTestEnvironment(guilds, time, plugIn, bots, host);
        await environment.TickAsync().ConfigureAwait(false);
        return environment;
    }

    /// <summary>
    /// Adds the configuration and the data of the castle siege to the game server.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    public static async ValueTask AddCastleSiegeAsync(IGameContext gameContext)
    {
        var configuration = gameContext.Configuration;
        var mock = Mock.Get(configuration);
        mock.Setup(c => c.Monsters).Returns(new List<MonsterDefinition>());
        mock.Setup(c => c.MagicEffects).Returns(new List<MagicEffectDefinition>());
        foreach (var number in new short[] { 216, 217, 218, 219, 221, 222 })
        {
            configuration.Monsters.Add(new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = number, ObjectKind = NpcObjectKind.PassiveNpc });
        }

        foreach (var (number, kind) in new[] { (CastleSiegeGate.MonsterNumber, NpcObjectKind.Gate), (CastleSiegeStatue.MonsterNumber, NpcObjectKind.Statue) })
        {
            var structure = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = number, ObjectKind = kind };
            structure.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1 });
            structure.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.DefenseBase, Value = 0 });
            configuration.Monsters.Add(structure);
        }

        var siegeMap = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 30 };
        siegeMap.UpdateTerrainFromResources();
        var hall = new BasicModel.ExitGate { Map = siegeMap, X1 = 164, Y1 = 198, X2 = 187, Y2 = 209 };
        var wayOut = new BasicModel.ExitGate { Map = siegeMap, X1 = 92, Y1 = 236, X2 = 95, Y2 = 238 };
        siegeMap.ExitGates.Add(new BasicModel.ExitGate { Map = siegeMap, X1 = 88, Y1 = 28, X2 = 95, Y2 = 35, IsSpawnGate = true });
        siegeMap.ExitGates.Add(hall);
        siegeMap.ExitGates.Add(wayOut);
        siegeMap.EnterGates.Add(new BasicModel.EnterGate { TargetGate = wayOut, X1 = 160, Y1 = 203, X2 = 161, Y2 = 205 });
        siegeMap.EnterGates.Add(new BasicModel.EnterGate { TargetGate = hall, X1 = 93, Y1 = 242, X2 = 95, Y2 = 243 });
        configuration.Maps.Add(siegeMap);
        configuration.Maps.Add(new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 31, TerrainData = new byte[(256 * 256) + 3] });

        using var persistenceContext = gameContext.PersistenceContextProvider.CreateNewContext(configuration);
        new CastleSiegeInitializer(persistenceContext, configuration).Initialize();
        await persistenceContext.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Registers the plugin of the castle siege at the points which matter for these tests.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="time">The time.</param>
    /// <returns>The plugin.</returns>
    public static CastleSiegePlugIn RegisterPlugIn(IGameContext gameContext, TimeProvider time)
    {
        // The game server has one already, which uses the time of the system.
        gameContext.PlugInManager.DeactivatePlugIn<CastleSiegePlugIn>();
        var plugIn = new CastleSiegePlugIn(time);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectRemovedFromMapPlugIn>(plugIn);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerSpawnGateSelectionPlugIn>(plugIn);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(plugIn);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IWarpGateEnteringPlugIn>(plugIn);
        return plugIn;
    }

    /// <summary>
    /// Lets the time pass, and runs the castle siege and the bots afterwards.
    /// </summary>
    /// <param name="duration">The duration, by default a second.</param>
    public async ValueTask TickAsync(TimeSpan? duration = null)
    {
        this.Time.Advance(duration ?? TimeSpan.FromSeconds(1));
        await this.PlugIn.ExecuteTaskAsync(this.Guilds.Context).ConfigureAwait(false);
        await this.ConfirmMapChangeAsync(this.Host).ConfigureAwait(false);
        await this.Handler.UpdateAsync(this.Now).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts a siege, and brings all bots to their places.
    /// </summary>
    /// <param name="playerAttacks">Whether the player attacks.</param>
    public async ValueTask StartAsync(bool playerAttacks = true)
    {
        Assert.That(await this.Handler.StartAsync(this.Host, playerAttacks, this.Settings, this.Now).ConfigureAwait(false), Is.EqualTo(BotSiegeStartResult.Success));
        for (var i = 0; i < 8; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts a siege, and skips the time until the battle begins.
    /// </summary>
    /// <param name="playerAttacks">Whether the player attacks.</param>
    public async ValueTask StartBattleAsync(bool playerAttacks = true)
    {
        await this.StartAsync(playerAttacks).ConfigureAwait(false);
        await this.TickAsync(TimeSpan.FromMinutes(this.Settings.SiegePreparationMinutes)).ConfigureAwait(false);
        for (var i = 0; i < 8; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
        }

        Assert.That(this.Siege.CurrentState, Is.EqualTo(CastleSiegeState.Start));
    }

    /// <summary>
    /// Gives the player attributes with which it hits and damages the gates.
    /// </summary>
    /// <param name="player">The player.</param>
    public static void MakeStrong(Player player)
    {
        foreach (var (attribute, value) in new[] { (Stats.AttackRatePvm, 100_000), (Stats.MinimumPhysBaseDmg, 5_000), (Stats.MaximumPhysBaseDmg, 5_000), (Stats.AttackDamageIncrease, 1) })
        {
            player.Attributes!.AddElement(new SimpleElement(value, AggregateType.AddRaw), attribute);
        }
    }

    /// <summary>
    /// Destroys the gate.
    /// </summary>
    /// <param name="position">The position of the gate.</param>
    public async ValueTask DestroyGateAsync(Point position)
    {
        var gate = this.Battle.GetStandingGates()[position];
        var attacker = this.Battle.Orders.First(order => order.IsAttacker).Bot;
        MakeStrong(attacker);
        for (var i = 0; i < 100 && gate.IsAlive; i++)
        {
            gate.Health = 1;
            await gate.AttackByAsync(attacker, null, false).ConfigureAwait(false);
        }

        Assert.That(gate.IsAlive, Is.False);
        await this.TickAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Puts the player at another place of the current map.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="position">The position.</param>
    public async ValueTask PlaceAsync(Player player, Point position)
    {
        await player.WarpToAsync(new BasicModel.ExitGate { Map = this.Battle.Map.Definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y }).ConfigureAwait(false);
        await this.ConfirmMapChangeAsync(player).ConfigureAwait(false);
    }

    /// <summary>
    /// Loads what is stored about the castle siege.
    /// </summary>
    /// <returns>The data.</returns>
    public async ValueTask<CastleSiegeData> LoadDataAsync()
    {
        using var context = this.Guilds.Context.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.Guilds.Context.Configuration);
        return (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).Single();
    }

    /// <summary>
    /// Does what the game client of a player does when it loaded the map. When the player landed on a place on which
    /// nobody can stand, the server moves it again, which has to be confirmed as well.
    /// </summary>
    private async ValueTask ConfirmMapChangeAsync(Player player)
    {
        for (var i = 0; i < 3 && player is not OfflinePlayer && player.CurrentMap is null; i++)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A time which only passes when a test wants it to.
    /// </summary>
    /// <param name="utcNow">The start.</param>
    internal sealed class ManualTime(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => this._utcNow;

        /// <summary>
        /// Lets the time pass.
        /// </summary>
        /// <param name="duration">The duration.</param>
        public void Advance(TimeSpan duration) => this._utcNow += duration;
    }
}
