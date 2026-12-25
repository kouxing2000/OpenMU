// <copyright file="BotGuildPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Organizes the server-side bots in guilds: one half of the bots fights on the side of the players,
/// the other half against them (see <see cref="BotCamps"/>). A guild master can call the bots of both
/// camps into a guild war (see <see cref="BotGuildWarHandler"/>).
/// </summary>
/// <remarks>
/// It's a feature plugin of the bots, listed in the admin panel next to them. The guilds are founded
/// once the bots of the game server are in the game, and stay when the feature is switched off again.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.BotGuildPlugIn_Name), Description = nameof(PlugInResources.BotGuildPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A3C5E1D7-6B24-4F0E-9D8A-51C7F2B36E94")]
public class BotGuildPlugIn
    : IFeaturePlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<BotGuildConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <summary>
    /// How often the guilds are completed. A new bot doesn't need its guild right away.
    /// </summary>
    private static readonly TimeSpan GuildCheckInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How often the alliances are checked, so that a guild master doesn't wait long for the allies.
    /// </summary>
    private static readonly TimeSpan DiplomacyCheckInterval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How often the running wars are checked: fast enough that a fighter who left is replaced soon.
    /// </summary>
    private static readonly TimeSpan WarCheckInterval = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<IGameContext, ServerState> _states = new();

    /// <inheritdoc />
    public BotGuildConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets the configuration of the bot guilds.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The configuration, or <c>null</c> when the feature is not active.</returns>
    public static BotGuildConfiguration? GetConfiguration(IGameContext gameContext)
        => gameContext.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>() is { } plugIn
            ? plugIn.Configuration ??= new BotGuildConfiguration()
            : null;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BotGuildConfiguration();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (gameContext is not IGameServerContext serverContext
            || BotFeaturePlugIn.IsServerShuttingDown(gameContext))
        {
            return;
        }

        // The timer fires every second and doesn't wait for the previous run.
        var state = this.GetState(gameContext);
        if (Interlocked.CompareExchange(ref state.IsRunning, 1, 0) != 0)
        {
            return;
        }

        var logger = gameContext.LoggerFactory.CreateLogger<BotGuildPlugIn>();
        try
        {
            await this.RunAsync(serverContext, state, logger).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The timer doesn't log it, and the periodic tasks after this one would be skipped.
            logger.LogError(ex, "The bot guilds couldn't be updated.");
        }
        finally
        {
            Interlocked.Exchange(ref state.IsRunning, 0);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        foreach (var state in this._states.Values)
        {
            state.NextGuildCheckUtc = default;
        }
    }

    /// <summary>
    /// Starts a guild war which the master of a bot guild accepted, see <see cref="BotGuildWarHandler.StartWarAsync"/>.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="botMaster">The bot which accepted the war.</param>
    /// <param name="requester">The human guild master.</param>
    /// <param name="acceptAsync">Accepts the war.</param>
    internal static async ValueTask StartWarAsync(IGameServerContext gameContext, OfflinePlayer botMaster, Player requester, Func<ValueTask> acceptAsync)
    {
        if (gameContext.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>() is { } plugIn
            && GetConfiguration(gameContext) is { } configuration)
        {
            await plugIn.GetWarHandler(gameContext).StartWarAsync(botMaster, requester, configuration, acceptAsync).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Requests that the alliances are checked right away, e.g. because one was formed.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    internal static void RequestDiplomacyCheck(IGameContext gameContext)
    {
        if (gameContext.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>() is { } plugIn)
        {
            plugIn.GetState(gameContext).NextDiplomacyCheckUtc = default;
        }
    }

    /// <summary>
    /// Gets the camps of the game server.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The camps.</returns>
    internal BotCamps GetCamps(IGameContext gameContext) => this.GetState(gameContext).Camps;

    /// <summary>
    /// Gets the handler of the guild wars of the game server.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <returns>The handler.</returns>
    internal BotGuildWarHandler GetWarHandler(IGameServerContext gameContext)
        => this.GetState(gameContext).GetWarHandler(gameContext);

    /// <summary>
    /// Founds the missing guilds, assigns the bots without a guild, and forms the alliances.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="logger">The logger.</param>
    internal async ValueTask UpdateGuildsAsync(IGameServerContext gameContext, ILogger logger)
    {
        var state = this.GetState(gameContext);
        var configuration = this.Configuration ??= new BotGuildConfiguration();
        state.ServerPosition ??= await BotServerPartition.GetServerPositionAsync(gameContext, logger).ConfigureAwait(false);
        var founder = new BotGuildFounder(gameContext, state.Camps, configuration, logger);
        var guilds = await founder.EnsureGuildsAsync(state.ServerPosition.Value.Index, state.ServerPosition.Value.Count).ConfigureAwait(false);
        await UpdateAlliancesAsync(gameContext, state.Camps, guilds, configuration, logger).ConfigureAwait(false);
    }

    /// <summary>
    /// Lets the whole ally camp join the alliance of a player's guild, on the player's own request.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="guildMaster">The master of the player's guild.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The names of the guilds which joined.</returns>
    internal async ValueTask<IReadOnlyList<string>> JoinAlliesAsync(IGameServerContext gameContext, Player guildMaster, ILogger logger)
    {
        var camps = this.GetCamps(gameContext);
        using var membershipLock = await camps.MembershipLock.LockAsync().ConfigureAwait(false);
        var diplomacy = new BotCampDiplomacy(gameContext, camps, logger);
        if (guildMaster.GuildStatus is not { } guildStatus
            || !await diplomacy.CanLeadAlliesAsync(guildMaster, camps.AllyLeaderGuildId).ConfigureAwait(false))
        {
            return [];
        }

        // The player asks again, so the guilds which were refused before get another chance.
        camps.RefusedAlliances.RemoveWhere(refusal => refusal.PlayerGuildId == guildStatus.GuildId);
        var newAllies = await diplomacy.JoinAlliesAsync(camps.Guilds, guildMaster).ConfigureAwait(false);
        if (newAllies.Count > 0)
        {
            camps.Update(camps.Guilds, guildStatus.GuildId, camps.EnemyLeaderGuildId);
        }

        return newAllies;
    }

    /// <summary>
    /// Makes the player the master of the guild which leads the ally camp.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="player">The player.</param>
    /// <returns>The result, and the name of the guild in question.</returns>
    internal ValueTask<(AllyLeadershipResult Result, string GuildName)> TakeOverAllyLeadershipAsync(IGameServerContext gameContext, Player player)
        => new AllyLeadership(gameContext, this.GetCamps(gameContext), this.Configuration ??= new BotGuildConfiguration()).TakeOverAsync(player);

    private static async ValueTask UpdateAlliancesAsync(IGameServerContext gameContext, BotCamps camps, IReadOnlyList<BotGuild> guilds, BotGuildConfiguration configuration, ILogger logger)
    {
        // Also held for the alliances, because a player may form one by command at the same time.
        using var membershipLock = await camps.MembershipLock.LockAsync().ConfigureAwait(false);
        var diplomacy = new BotCampDiplomacy(gameContext, camps, logger);
        var enemyLeaderId = await diplomacy.EnsureEnemyAllianceAsync(guilds).ConfigureAwait(false);
        await diplomacy.EnsureHostilityAsync(guilds, enemyLeaderId, configuration.AreCampsHostile).ConfigureAwait(false);
        var allyLeaderId = await diplomacy.FindAllyLeaderAsync(guilds).ConfigureAwait(false);
        if (configuration.JoinPlayerAlliance
            && await diplomacy.FindAllyLeaderMasterAsync(allyLeaderId).ConfigureAwait(false) is { } guildMaster
            && await diplomacy.JoinAlliesAsync(guilds, guildMaster).ConfigureAwait(false) is { Count: > 0 } newAllies)
        {
            allyLeaderId = guildMaster.GuildStatus?.GuildId ?? 0;
            await guildMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildsJoinedAllianceFormat), string.Join(", ", newAllies)).ConfigureAwait(false);
        }

        camps.Update(guilds, allyLeaderId, enemyLeaderId);
    }

    private async ValueTask RunAsync(IGameServerContext gameContext, ServerState state, ILogger logger)
    {
        var now = DateTime.UtcNow;
        if (now >= state.NextWarCheckUtc)
        {
            state.NextWarCheckUtc = now + WarCheckInterval;
            await state.GetWarHandler(gameContext).UpdateAsync(this.Configuration ??= new BotGuildConfiguration(), now).ConfigureAwait(false);
        }

        if (!BotFeaturePlugIn.IsPopulationReady(gameContext))
        {
            return;
        }

        if (now >= state.NextGuildCheckUtc)
        {
            state.NextGuildCheckUtc = now + GuildCheckInterval;
            state.NextDiplomacyCheckUtc = now + DiplomacyCheckInterval;
            await this.UpdateGuildsAsync(gameContext, logger).ConfigureAwait(false);
        }
        else if (now >= state.NextDiplomacyCheckUtc && state.Camps.Guilds.Count > 0)
        {
            state.NextDiplomacyCheckUtc = now + DiplomacyCheckInterval;
            await UpdateAlliancesAsync(gameContext, state.Camps, state.Camps.Guilds, this.Configuration ??= new BotGuildConfiguration(), logger).ConfigureAwait(false);
        }
        else
        {
            // Nothing is due.
        }
    }

    private ServerState GetState(IGameContext gameContext) => this._states.GetOrAdd(gameContext, _ => new ServerState());

    /// <summary>
    /// What the plugin knows about one game server. The plugin instance is shared by all game servers of a process.
    /// </summary>
    private sealed class ServerState
    {
        private int _isRunning;
        private BotGuildWarHandler? _warHandler;

        /// <summary>
        /// Gets the camps of the bot guilds.
        /// </summary>
        public BotCamps Camps { get; } = new();

        /// <summary>
        /// Gets or sets the position of the game server among all game servers.
        /// </summary>
        public (int Index, int Count)? ServerPosition { get; set; }

        /// <summary>
        /// Gets or sets the time of the next check of the guilds.
        /// </summary>
        public DateTime NextGuildCheckUtc { get; set; }

        /// <summary>
        /// Gets or sets the time of the next check of the alliances.
        /// </summary>
        public DateTime NextDiplomacyCheckUtc { get; set; }

        /// <summary>
        /// Gets or sets the time of the next check of the running wars.
        /// </summary>
        public DateTime NextWarCheckUtc { get; set; }

        /// <summary>
        /// Gets a reference to the flag which is 1 while the periodic task runs, for its interlocked guard.
        /// </summary>
        public ref int IsRunning => ref this._isRunning;

        /// <summary>
        /// Gets the handler of the guild wars, which is created with its first use.
        /// </summary>
        /// <param name="gameContext">The context of the game server.</param>
        /// <returns>The handler.</returns>
        public BotGuildWarHandler GetWarHandler(IGameServerContext gameContext)
            => LazyInitializer.EnsureInitialized(
                ref this._warHandler,
                () => new BotGuildWarHandler(gameContext, gameContext.LoggerFactory.CreateLogger<BotGuildWarHandler>()));
    }
}
