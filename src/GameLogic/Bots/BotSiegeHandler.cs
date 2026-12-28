// <copyright file="BotSiegeHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;
using Nito.AsyncEx;

/// <summary>
/// Runs the castle sieges which a player starts at any time against the alliance of the other bots.
/// </summary>
/// <remarks>
/// The rules of the battle itself are the ones of the castle siege, see <see cref="CastleSiegePlugIn.StartBattleAsync"/>.
/// This handler brings the bots there and back, gives them their tasks (see <see cref="BotSiege"/>), and tells
/// the players how it goes.
/// </remarks>
internal sealed class BotSiegeHandler
{
    /// <summary>
    /// The highest number of bots which are brought to another place per update, so that not all of them appear at once.
    /// </summary>
    private const int MovesPerUpdate = 15;

    /// <summary>
    /// How long a siege goes on without a human player on the map.
    /// </summary>
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(3);

    /// <summary>
    /// The least time between two messages about the switches.
    /// </summary>
    private static readonly TimeSpan SwitchMessageInterval = TimeSpan.FromSeconds(30);

    private readonly IGameContext _gameContext;
    private readonly ILogger _logger;
    private readonly AsyncLock _lock = new();
    private readonly Queue<(OfflinePlayer Bot, ExitGate? WayBack)> _returningBots = new();
    private readonly Dictionary<OfflinePlayer, ExitGate> _origins = new();
    private CastleSiegeState _announcedState;
    private int _announcedStage;
    private DateTime _nextSwitchMessageUtc;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotSiegeHandler"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="logger">The logger.</param>
    public BotSiegeHandler(IGameContext gameContext, ILogger logger)
    {
        this._gameContext = gameContext;
        this._logger = logger;
    }

    /// <summary>
    /// Gets the current siege, or <c>null</c> if there is none.
    /// </summary>
    public BotSiege? Siege { get; private set; }

    /// <summary>
    /// Starts a siege. The player has to be a guild master, and fights together with the alliance of the guild.
    /// </summary>
    /// <param name="host">The player.</param>
    /// <param name="playerAttacks">Whether the player attacks the castle; otherwise, it's defended by the player.</param>
    /// <param name="configuration">The configuration of the bots.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The result.</returns>
    public async ValueTask<BotSiegeStartResult> StartAsync(Player host, bool playerAttacks, BotConfiguration configuration, DateTime now)
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (this.Siege is not null)
        {
            return BotSiegeStartResult.BattleIsOngoing;
        }

        if (!IsFree(host))
        {
            return BotSiegeStartResult.PlayerIsBusy;
        }

        if (this.GetPlugIn() is not { } plugIn
            || plugIn.GetContext(this._gameContext) is not { Configuration.CastleSiegeMapDefinition: { } mapDefinition } context
            || BotSiegeField.TryCreate(context.Configuration) is not { } field
            || await this._gameContext.GetMapAsync((ushort)mapDefinition.Number).ConfigureAwait(false) is not { } map)
        {
            return BotSiegeStartResult.NotAvailable;
        }

        // It's checked last, because a player who isn't the master may become it to start the siege.
        if (host.GuildStatus is not { Position: GuildPosition.GuildMaster } guildStatus)
        {
            return BotSiegeStartResult.NotGuildMaster;
        }

        var opponentGuildId = this.FindOpponentGuild(guildStatus.GuildId);
        if (opponentGuildId == 0)
        {
            return BotSiegeStartResult.NoOpponents;
        }

        var battle = new CastleSiegeRequestedBattle
        {
            AttackingGuildId = playerAttacks ? guildStatus.GuildId : opponentGuildId,
            DefendingGuildId = playerAttacks ? opponentGuildId : guildStatus.GuildId,
            Preparation = TimeSpan.FromMinutes(configuration.SiegePreparationMinutes),
            Duration = TimeSpan.FromMinutes(configuration.SiegeDurationMinutes),
            StructureHealthPercent = configuration.SiegeStructureHealthPercent,
            EndsWithCapture = configuration.SiegeEndsWithCapture,
        };
        switch (await plugIn.StartBattleAsync(this._gameContext, battle).ConfigureAwait(false))
        {
            case CastleSiegeBattleStartResult.NotAvailable:
                return BotSiegeStartResult.NotAvailable;
            case CastleSiegeBattleStartResult.BattleIsOngoing:
                return BotSiegeStartResult.BattleIsOngoing;
            case CastleSiegeBattleStartResult.NoOpponents:
                return BotSiegeStartResult.NoOpponents;
        }

        var siege = new BotSiege(host, context, battle, map, field, now) { HallGuards = configuration.SiegeHallGuards };
        this.Siege = siege;
        await this.BringBotsAsync(siege, playerAttacks, configuration).ConfigureAwait(false);
        await this.AddBotsAsync(siege, configuration).ConfigureAwait(false);
        if (siege.Orders.All(order => order.IsAttacker == playerAttacks))
        {
            this.Siege = null;
            this.ReleaseBots(siege);
            await plugIn.CancelBattleAsync(this._gameContext, battle).ConfigureAwait(false);
            return BotSiegeStartResult.NoOpponents;
        }

        this._announcedState = CastleSiegeState.Ready;
        this._announcedStage = 0;
        siege.Update(now);
        if (context.GetRespawnGate(playerAttacks ? CastleSiegeJoinSide.Attack1 : CastleSiegeJoinSide.Defense) is { } gate)
        {
            await host.WarpToAsync(gate).ConfigureAwait(false);
        }

        var (attackers, defenders) = (siege.Orders.Count(order => order.IsAttacker), siege.Orders.Count(order => !order.IsAttacker));
        this._logger.LogInformation("Castle siege of '{Player}', who {Role}: {Attackers} bots attack, {Defenders} defend.", host.Name, playerAttacks ? "attacks" : "defends", attackers, defenders);
        await this.ShowToHumansAsync(siege, playerAttacks ? nameof(PlayerMessage.SiegeAttackStartedFormat) : nameof(PlayerMessage.SiegeDefenseStartedFormat), configuration.SiegePreparationMinutes, attackers, defenders).ConfigureAwait(false);
        await this.ShowToHumansAsync(siege, playerAttacks ? nameof(PlayerMessage.SiegeHowToAttackFormat) : nameof(PlayerMessage.SiegeHowToDefend), context.Configuration.CrownHoldTimeSeconds).ConfigureAwait(false);
        return BotSiegeStartResult.Success;
    }

    /// <summary>
    /// Cancels the current siege, so that nobody wins it.
    /// </summary>
    /// <returns><c>true</c>, if there was a siege.</returns>
    public async ValueTask<bool> StopAsync()
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (this.Siege is not { } siege)
        {
            return false;
        }

        await this.CancelAsync(siege).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Updates the tasks of the bots, and checks the end of the current siege.
    /// </summary>
    /// <param name="now">The current time.</param>
    public async ValueTask UpdateAsync(DateTime now)
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        await this.ReturnBotsAsync().ConfigureAwait(false);
        if (this.Siege is not { } siege)
        {
            return;
        }

        if (!siege.IsActive)
        {
            await this.FinishAsync(siege).ConfigureAwait(false);
            return;
        }

        if (siege.Context.GetSiegePlayers().Any(player => player is not OfflinePlayer))
        {
            siege.LastHumanUtc = now;
        }
        else if (now - siege.LastHumanUtc >= AbandonedAfter)
        {
            await this.CancelAsync(siege).ConfigureAwait(false);
            return;
        }
        else
        {
            // Maybe the player comes back.
        }

        siege.EnlistDismissedEscorts();
        var state = siege.Context.CurrentState;
        if (state != this._announcedState && state == CastleSiegeState.Start)
        {
            // The start of the battle brought everybody to the area of the own side. By now, it's also known who hits from a distance.
            siege.AssignPosts();
        }

        siege.Update(now);
        await this.MoveBotsAsync(siege).ConfigureAwait(false);
        await this.AnnounceAsync(siege, state, now).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines whether the player can go to the castle right now.
    /// </summary>
    private static bool IsFree(Player player)
        => player.PlayerState.CurrentState == PlayerState.EnteredWorld
           && player.IsAlive
           && player.CurrentMap is not null
           && player.CurrentMiniGame is null
           && player.GuildWarContext is null
           && player.DuelRoom is null;

    private static ExitGate CreateGate(GameMapDefinition map, Point place)
        => new() { Map = map, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y };

    private CastleSiegePlugIn? GetPlugIn()
        => this._gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<CastleSiegePlugIn>().FirstOrDefault();

    /// <summary>
    /// Finds the guild which leads the camp against which the guild of the player fights.
    /// </summary>
    private uint FindOpponentGuild(uint guildId)
    {
        if (BotCamps.Get(this._gameContext) is not { } camps)
        {
            return 0;
        }

        return camps.GetCamp(guildId) != BotCamp.Enemy
            ? camps.EnemyLeaderGuildId
            : camps.AllyLeaderGuildId != 0 ? camps.AllyLeaderGuildId : camps.GetGuilds(BotCamp.Ally).FirstOrDefault()?.Id ?? 0;
    }

    /// <summary>
    /// Brings the strongest bots of both sides into the game.
    /// </summary>
    private async ValueTask BringBotsAsync(BotSiege siege, bool playerAttacks, BotConfiguration configuration)
    {
        if (BotPopulation.Get(this._gameContext) is not { } population || BotCamps.Get(this._gameContext) is not { } camps)
        {
            return;
        }

        var start = DateTime.UtcNow;
        await siege.Host.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SiegeTroopsAreComing)).ConfigureAwait(false);
        var guilds = camps.Guilds.Select(guild => guild.Id)
            .Append(camps.AllyLeaderGuildId)
            .Append(siege.Host.GuildStatus!.GuildId)
            .Distinct()
            .Select(id => (Id: id, Side: siege.Context.GetFinalGuild(id)?.Side))
            .Where(guild => guild.Side is not (null or CastleSiegeJoinSide.None))
            .ToLookup(guild => guild.Side != CastleSiegeJoinSide.Defense, guild => guild.Id);
        var arrivals = await population.BringGuildMembersAsync(guilds[true].ToList(), configuration.SiegeMaximumAttackers, entry => -entry.Level).ConfigureAwait(false)
                       + await population.BringGuildMembersAsync(guilds[false].ToList(), playerAttacks ? configuration.SiegeMaximumDefenders : configuration.SiegeMaximumAttackers, entry => -entry.Level).ConfigureAwait(false);
        this._logger.LogInformation("{Count} bots came for the castle siege of '{Player}' after {Duration}.", arrivals, siege.HostName, DateTime.UtcNow - start);
    }

    private async ValueTask AddBotsAsync(BotSiege siege, BotConfiguration configuration)
    {
        // Bots which didn't return from the previous siege yet can take part right away.
        while (this._returningBots.TryDequeue(out var entry))
        {
            entry.Bot.SiegeOrder = null;
            if (entry.WayBack is { } wayBack)
            {
                this._origins[entry.Bot] = wayBack;
            }
        }

        var hostSide = siege.Context.GetFinalGuild(siege.Host.GuildStatus!.GuildId)?.Side;
        var bots = (await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false))
            .Select(bot => (Bot: bot, Side: bot.GuildStatus is { } guildStatus ? siege.Context.GetFinalGuild(guildStatus.GuildId)?.Side : null))
            .Where(entry => entry.Side is not (null or CastleSiegeJoinSide.None)
                            && (BotPartyHandler.IsAvailable(entry.Bot)
                                || (entry.Side == hostSide && entry.Bot.SiegeOrder is null && siege.Host.Party?.PartyList.Contains(entry.Bot) == true)))
            .OrderByDescending(entry => entry.Bot.Level)
            .ToLookup(entry => entry.Side != CastleSiegeJoinSide.Defense, entry => entry.Bot);
        var attackers = bots[true].Take(configuration.SiegeMaximumAttackers).ToList();

        // A player who defends gets as many allies as opponents. Otherwise, the castle would fall within minutes.
        var maximumDefenders = hostSide == CastleSiegeJoinSide.Defense ? attackers.Count : configuration.SiegeMaximumDefenders;
        siege.AddBots(attackers, true);
        siege.AddBots(bots[false].Take(maximumDefenders).ToList(), false);

        foreach (var order in siege.Orders)
        {
            var bot = order.Bot;
            if (bot.CurrentMap is { } map)
            {
                this._origins.TryAdd(bot, CreateGate(map.Definition, bot.Position));
            }

            if (order.IsEscort)
            {
                continue;
            }

            if (ReferenceEquals(bot.CurrentMap, siege.Map))
            {
                order.IsDeploying = true;
            }

            // Otherwise, members of the same party could end up on both sides.
            await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
        }

        foreach (var bot in this._origins.Keys.Where(bot => !ReferenceEquals(bot.SiegeOrder?.Siege, siege)).ToList())
        {
            this._origins.Remove(bot, out var wayBack);
            this._returningBots.Enqueue((bot, wayBack));
        }
    }

    /// <summary>
    /// Brings the bots to the castle, and the defenders to their posts behind the closed gates.
    /// </summary>
    private async ValueTask MoveBotsAsync(BotSiege siege)
    {
        if (siege.Context.CurrentState is not (CastleSiegeState.Ready or CastleSiegeState.Start))
        {
            return;
        }

        var orders = siege.Orders
            .Where(order => order is { IsEscort: false, Bot.IsAlive: true }
                            && order.Bot.PlayerState.CurrentState == PlayerState.EnteredWorld
                            && (order.IsDeploying || !ReferenceEquals(order.Bot.CurrentMap, siege.Map)))
            .Take(MovesPerUpdate);
        foreach (var order in orders)
        {
            var gate = order is { IsDeploying: true, Task: { } task }
                ? CreateGate(siege.Map.Definition, task.Place)
                : siege.Context.GetRespawnGate(order.IsAttacker ? CastleSiegeJoinSide.Attack1 : CastleSiegeJoinSide.Defense);
            order.IsDeploying = false;
            if (gate is not null)
            {
                await order.Bot.WarpToAsync(gate).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask AnnounceAsync(BotSiege siege, CastleSiegeState state, DateTime now)
    {
        if (state != this._announcedState)
        {
            this._announcedState = state;
            if (state == CastleSiegeState.Start)
            {
                await this.ShowToHumansAsync(siege, nameof(PlayerMessage.SiegeBattleStartedFormat), (int)siege.Battle.Duration.TotalMinutes, siege.Field.GateLines.Count).ConfigureAwait(false);
            }
        }

        if (state != CastleSiegeState.Start)
        {
            return;
        }

        if (siege.Stage > this._announcedStage)
        {
            this._announcedStage = siege.Stage;
            this._logger.LogInformation("Castle siege of '{Player}': line {Stage} of {Lines} is broken after {Duration}.", siege.HostName, siege.Stage, siege.Field.GateLines.Count, now - siege.Context.StateStartTimeUtc);
            var isLast = siege.Stage == siege.Field.GateLines.Count;
            await this.ShowToHumansAsync(siege, isLast ? nameof(PlayerMessage.SiegeLastLineBroken) : nameof(PlayerMessage.SiegeLineBrokenFormat), siege.Stage, siege.Field.GateLines.Count).ConfigureAwait(false);
        }

        if (siege.Stage == siege.Field.GateLines.Count && this._logger.IsEnabled(LogLevel.Debug))
        {
            var inHall = siege.Orders.Where(order => order.Bot.IsAlive && siege.Field.IsInHall(order.Bot.Position)).ToList();
            this._logger.LogDebug(
                "Castle siege of '{Player}': {Attackers} attackers and {Defenders} defenders are in the hall, both switches taken: {AreSwitchesTaken}, crown: {CrownUser} {CrownTime}.",
                siege.HostName,
                inHall.Count(order => order.IsAttacker),
                inHall.Count(order => !order.IsAttacker),
                siege.AreSwitchesTaken,
                siege.Context.CrownUser?.Name,
                siege.Context.CrownAccumulatedTime);
        }

        if (siege.AreSwitchesTaken && now >= this._nextSwitchMessageUtc)
        {
            this._nextSwitchMessageUtc = now + SwitchMessageInterval;
            await this.ShowToHumansAsync(siege, nameof(PlayerMessage.SiegeSwitchesTakenFormat), siege.Context.Configuration.CrownHoldTimeSeconds).ConfigureAwait(false);
        }
    }

    private async ValueTask CancelAsync(BotSiege siege)
    {
        if (this.GetPlugIn() is { } plugIn)
        {
            await plugIn.CancelBattleAsync(this._gameContext, siege.Battle).ConfigureAwait(false);
        }

        await this.FinishAsync(siege).ConfigureAwait(false);
    }

    private async ValueTask FinishAsync(BotSiege siege)
    {
        this.Siege = null;
        this.ReleaseBots(siege);
        var message = siege.Battle.IsCaptured switch
        {
            true => nameof(PlayerMessage.SiegeCastleTaken),
            false => nameof(PlayerMessage.SiegeCastleHeld),
            null => nameof(PlayerMessage.SiegeCancelled),
        };
        this._logger.LogInformation("The castle siege of '{Player}' is over, castle taken: {IsCaptured}.", siege.HostName, siege.Battle.IsCaptured);
        await this.ShowToHumansAsync(siege, message).ConfigureAwait(false);
    }

    private void ReleaseBots(BotSiege siege)
    {
        foreach (var order in siege.Orders)
        {
            order.Task = null;
            if (order.IsEscort)
            {
                order.Bot.SiegeOrder = null;
            }
            else
            {
                this._returningBots.Enqueue((order.Bot, this._origins.GetValueOrDefault(order.Bot)));
            }
        }

        this._origins.Clear();
    }

    /// <summary>
    /// Brings the bots back to where they were before the siege.
    /// </summary>
    private async ValueTask ReturnBotsAsync()
    {
        for (var i = 0; i < MovesPerUpdate && this._returningBots.TryDequeue(out var entry); i++)
        {
            var (bot, wayBack) = entry;
            try
            {
                bot.SiegeOrder = null;
                if (wayBack is null
                    || bot.PlayerState.CurrentState.IsDisconnectedOrFinished()
                    || bot.CurrentMap?.Definition.Number != this._gameContext.Configuration.CastleSiegeConfiguration?.CastleSiegeMapDefinition?.Number)
                {
                    continue;
                }

                if (bot.IsAlive)
                {
                    await bot.WarpToAsync(wayBack).ConfigureAwait(false);
                }
                else
                {
                    await bot.RespawnAtAsync(wayBack).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "'{Bot}' couldn't return from the castle siege.", bot.Name);
            }
        }
    }

    private async ValueTask ShowToHumansAsync(BotSiege siege, string message, params object[] arguments)
    {
        // The host may have logged in again in the meantime.
        var host = this._gameContext.GetPlayerByCharacterName(siege.HostName) ?? siege.Host;
        var players = siege.Context.GetSiegePlayers().Append(host)
            .Distinct()
            .Where(player => player is not OfflinePlayer && !player.PlayerState.CurrentState.IsDisconnectedOrFinished());
        foreach (var player in players)
        {
            await player.ShowLocalizedBlueMessageAsync(message, arguments).ConfigureAwait(false);
        }
    }
}
