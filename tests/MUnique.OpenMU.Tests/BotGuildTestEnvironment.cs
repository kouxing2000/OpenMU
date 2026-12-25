// <copyright file="BotGuildTestEnvironment.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameServer;
using MUnique.OpenMU.GuildServer;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.Persistence.InMemory;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A game server with a real guild server behind it, on which the bot guilds can be tested.
/// </summary>
internal sealed class BotGuildTestEnvironment
{
    /// <summary>
    /// The maximum number of guilds in an alliance, like in the original game.
    /// </summary>
    internal const int MaximumAllianceSize = 5;

    /// <summary>
    /// The width of the safezone at the left border of the maps.
    /// </summary>
    internal const byte SafezoneWidth = 20;

    private BotGuildTestEnvironment(GameServerContext context, IGuildServer guildServer)
    {
        this.Context = context;
        this.GuildServer = guildServer;
    }

    /// <summary>
    /// Gets the context of the game server.
    /// </summary>
    public GameServerContext Context { get; }

    /// <summary>
    /// Gets the guild server.
    /// </summary>
    public IGuildServer GuildServer { get; }

    /// <summary>
    /// Gets the active plugin.
    /// </summary>
    public BotGuildPlugIn PlugIn => this.Context.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>()!;

    /// <summary>
    /// Gets the known camps.
    /// </summary>
    public BotCamps Camps => this.PlugIn.GetCamps(this.Context);

    /// <summary>
    /// Gets the map on which the players start, with the number 0. It's set when the first one enters
    /// the game. There is a second one with the number 1, see <see cref="GetMapAsync"/>. Everything on
    /// them is walkable, and their columns below <see cref="SafezoneWidth"/> are a safezone.
    /// </summary>
    public GameMap Map { get; private set; } = null!;

    /// <summary>
    /// Gets the logger.
    /// </summary>
    public ILogger Logger { get; } = NullLogger.Instance;

    /// <summary>
    /// Creates the environment.
    /// </summary>
    /// <param name="configuration">The configuration of the bot guilds.</param>
    /// <param name="activePlugIns">Other plugins which should be active.</param>
    /// <returns>The environment.</returns>
    public static BotGuildTestEnvironment Create(BotGuildConfiguration? configuration = null, params Type[] activePlugIns)
    {
        var persistenceProvider = new InMemoryPersistenceContextProvider();
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        gameConfiguration.MaximumPartySize = 5;
        gameConfiguration.Maps.Clear();
        gameConfiguration.Maps.Add(CreateMapDefinition(0));
        gameConfiguration.Maps.Add(CreateMapDefinition(1));
        gameConfiguration.GlobalBaseAttributeValues.Add(new ConstValueAttribute(MaximumAllianceSize, Stats.MaximumAllianceSize));
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInConfigurations = activePlugIns.Append(typeof(BotGuildPlugIn))
            .Select(type => new PlugInConfiguration { TypeId = type.GUID, IsActive = true })
            .ToList();

        var gameServer = new Mock<IGameServer>();
        var guildServer = new OpenMU.GuildServer.GuildServer(
            new GuildChangeToGameServerPublisher(new Dictionary<int, IGameServer> { { 0, gameServer.Object } }),
            persistenceProvider,
            new NullLogger<OpenMU.GuildServer.GuildServer>());
        var context = new GameServerContext(
            new Persistence.BasicModel.GameServerDefinition
            {
                GameConfiguration = gameConfiguration,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration(),
            },
            guildServer,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            persistenceProvider,
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(plugInConfigurations, new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());

        // The tests run the tasks on their own. The timer would run all periodic plugins, e.g. the
        // invasions, which can't work with the incomplete configuration.
        context.StopPeriodicTasks();
        mapInitializer.PlugInManager = context.PlugInManager;
        mapInitializer.PathFinderPool = context.PathFinderPool;

        gameServer.Setup(server => server.AssignGuildToPlayerAsync(It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
            .Returns(async (string name, GuildMemberStatus status) =>
            {
                if (await FindPlayerAsync(context, name).ConfigureAwait(false) is not { } player)
                {
                    return false;
                }

                player.GuildStatus = status;
                await context.RegisterGuildMemberAsync(player).ConfigureAwait(false);
                return true;
            });
        gameServer.Setup(server => server.GuildPlayerKickedAsync(It.IsAny<string>()))
            .Returns(async (string name) =>
            {
                if (await FindPlayerAsync(context, name).ConfigureAwait(false) is { } player)
                {
                    await context.UnregisterGuildMemberAsync(player).ConfigureAwait(false);
                    player.GuildStatus = null;
                }
            });
        gameServer.Setup(server => server.GuildHostilityChangedAsync(It.IsAny<uint>(), It.IsAny<IReadOnlyList<uint>>(), It.IsAny<uint>(), It.IsAny<IReadOnlyList<uint>>(), It.IsAny<bool>()))
            .Returns((uint guildA, IReadOnlyList<uint> allianceA, uint guildB, IReadOnlyList<uint> allianceB, bool created) =>
            {
                context.UpdateGuildHostility(guildA, allianceA, guildB, allianceB, created);
                return ValueTask.CompletedTask;
            });

        var environment = new BotGuildTestEnvironment(context, guildServer);
        environment.PlugIn.Configuration = configuration ?? new BotGuildConfiguration();
        return environment;
    }

    /// <summary>
    /// Gets a map of the game server.
    /// </summary>
    /// <param name="number">The number of the map.</param>
    /// <returns>The map.</returns>
    public async ValueTask<GameMap> GetMapAsync(ushort number) => (await this.Context.GetMapAsync(number).ConfigureAwait(false))!;

    /// <summary>
    /// Adds a bot to the game.
    /// </summary>
    /// <param name="name">The name of the bot.</param>
    /// <param name="level">The level.</param>
    /// <returns>The bot.</returns>
    public async ValueTask<OfflinePlayer> AddBotAsync(string name, int level)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(this.Context).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        await this.EnterAsync(bot, name, level).ConfigureAwait(false);
        return bot;
    }

    /// <summary>
    /// Adds bots with evenly spread levels to the game.
    /// </summary>
    /// <param name="count">The number of bots.</param>
    /// <param name="minimumLevel">The lowest level.</param>
    /// <param name="maximumLevel">The highest level.</param>
    /// <returns>The bots.</returns>
    public async ValueTask<List<OfflinePlayer>> AddBotsAsync(int count, int minimumLevel, int maximumLevel)
    {
        var result = new List<OfflinePlayer>(count);
        for (var i = 0; i < count; i++)
        {
            var level = count == 1 ? maximumLevel : minimumLevel + ((maximumLevel - minimumLevel) * i / (count - 1));
            result.Add(await this.AddBotAsync($"Bot{i:000}", level).ConfigureAwait(false));
        }

        return result;
    }

    /// <summary>
    /// Adds a human player to the game.
    /// </summary>
    /// <param name="name">The name of the character.</param>
    /// <param name="level">The level.</param>
    /// <returns>The player.</returns>
    public async ValueTask<Player> AddHumanAsync(string name, int level = 200)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this.Context).ConfigureAwait(false);
        await this.EnterAsync(player, name, level).ConfigureAwait(false);
        return player;
    }

    /// <summary>
    /// Adds a human player who is the master of a new guild.
    /// </summary>
    /// <param name="name">The name of the character.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The player.</returns>
    public async ValueTask<Player> AddHumanGuildMasterAsync(string name, string guildName)
    {
        var player = await this.AddHumanAsync(name).ConfigureAwait(false);
        await this.GuildServer.CreateGuildAsync(guildName, player.Name, player.SelectedCharacter!.Id, new byte[32], this.Context.Id).ConfigureAwait(false);
        return player;
    }

    /// <summary>
    /// Runs one pass of the plugin: founding, assigning and the alliances.
    /// </summary>
    public ValueTask UpdateGuildsAsync() => this.PlugIn.UpdateGuildsAsync(this.Context, this.Logger);

    /// <summary>
    /// Runs one check of the guild wars.
    /// </summary>
    /// <param name="now">The time of the check.</param>
    public ValueTask UpdateWarsAsync(DateTime now) => this.PlugIn.GetWarHandler(this.Context).UpdateAsync(this.PlugIn.Configuration!, now);

    /// <summary>
    /// Gets the identifiers of the guilds which are in the alliance of the guild.
    /// </summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>The identifiers.</returns>
    public async ValueTask<List<uint>> GetAllianceAsync(uint guildId)
        => (await this.GuildServer.GetAllianceGuildsAsync(guildId).ConfigureAwait(false)).Select(guild => guild.Id).ToList();

    /// <summary>
    /// Puts the player on the map.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    public async ValueTask MoveToMapAsync(Player player, GameMap map)
    {
        if (player.CurrentMap is { } currentMap)
        {
            await currentMap.RemoveAsync(player).ConfigureAwait(false);
        }

        player.SetCurrentMapSilently(map);
        await map.AddAsync(player).ConfigureAwait(false);
    }

    /// <summary>
    /// Requests a guild war like a player does, and lets the master of the bot guild answer.
    /// </summary>
    /// <param name="player">The guild master.</param>
    /// <param name="guild">The bot guild.</param>
    /// <returns>The master of the bot guild.</returns>
    public async ValueTask<OfflinePlayer> RequestWarAsync(Player player, BotGuild guild)
    {
        var botMaster = await this.GetMasterAsync(guild).ConfigureAwait(false);
        await new GuildWarRequestAction().RequestWarAsync(player, guild.Name).ConfigureAwait(false);
        await BotGuildAnswerHandler.ProcessAsync(botMaster, DateTime.UtcNow.AddSeconds(5)).ConfigureAwait(false);
        return botMaster;
    }

    /// <summary>
    /// Gets the master of the bot guild.
    /// </summary>
    /// <param name="guild">The bot guild.</param>
    /// <returns>The master.</returns>
    public async ValueTask<OfflinePlayer> GetMasterAsync(BotGuild guild)
        => (OfflinePlayer)(await FindPlayerAsync(this.Context, guild.MasterName).ConfigureAwait(false))!;

    private static GameMapDefinition CreateMapDefinition(short number)
    {
        // Terrain attribute 0 is walkable ground, 1 is walkable safezone.
        var terrain = new byte[(256 * 256) + 3];
        for (var y = 0; y < 256; y++)
        {
            Array.Fill(terrain, (byte)1, 3 + (y * 256), SafezoneWidth);
        }

        return new Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = number, TerrainData = terrain };
    }

    private static async ValueTask<Player?> FindPlayerAsync(GameServerContext context, string name)
        => (await context.GetPlayersAsync().ConfigureAwait(false)).FirstOrDefault(player => player.Name == name);

    private async ValueTask EnterAsync(Player player, string name, int level)
    {
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.SelectedCharacter.Name = name;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.IsAlive = true;
        player.Attributes![Stats.Level] = level;
        player.Position = new Point(100, 100);
        await this.Context.AddPlayerAsync(player).ConfigureAwait(false);
        this.Map ??= await this.GetMapAsync(0).ConfigureAwait(false);
        await this.MoveToMapAsync(player, this.Map).ConfigureAwait(false);
    }
}
