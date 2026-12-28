// <copyright file="BotGuildWarHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.Interfaces;
using Nito.AsyncEx;

/// <summary>
/// Runs the guild wars between a player and the bots of one game server: it calls the bots of both
/// camps into the war, keeps both sides equal in number, and makes sure that every war comes to an end.
/// </summary>
/// <remarks>
/// The game itself only takes the masters and their parties into a war, and a normal war has neither a
/// time limit nor an end when somebody leaves.
/// </remarks>
internal sealed class BotGuildWarHandler
{
    /// <summary>
    /// How long the next kill may take after the time ran out with a draw, before the war is cancelled.
    /// </summary>
    private static readonly TimeSpan MaximumSuddenDeath = TimeSpan.FromMinutes(5);

    private readonly IGameServerContext _gameContext;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<GuildWarScore, BotBattle> _battles = new();
    private readonly AsyncLock _updateLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BotGuildWarHandler"/> class.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="logger">The logger.</param>
    public BotGuildWarHandler(IGameServerContext gameContext, ILogger logger)
    {
        this._gameContext = gameContext;
        this._logger = logger;
    }

    /// <summary>
    /// Gets the running battles.
    /// </summary>
    public IReadOnlyCollection<BotBattle> Battles => this._battles.Values.ToList();

    /// <summary>
    /// Starts a war which a bot accepted.
    /// </summary>
    /// <param name="botMaster">The bot which accepted the war.</param>
    /// <param name="requester">The human guild master.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="acceptAsync">Accepts the war, so that it starts with both masters and their parties.</param>
    public async ValueTask StartWarAsync(OfflinePlayer botMaster, Player requester, BotGuildConfiguration configuration, Func<ValueTask> acceptAsync)
    {
        using (await this._updateLock.LockAsync().ConfigureAwait(false))
        {
            if (botMaster.GuildWarContext is not { State: GuildWarState.Requested } botSide
                || requester.GuildWarContext is not { State: GuildWarState.Requested } playerSide)
            {
                return;
            }

            var players = await this._gameContext.GetPlayersAsync().ConfigureAwait(false);
            var battle = new BotBattle(playerSide, botSide, requester, botMaster, DateTime.UtcNow);
            if (await this.BringFightersAsync(battle, configuration).ConfigureAwait(false))
            {
                players = await this._gameContext.GetPlayersAsync().ConfigureAwait(false);
            }

            var (playerSideReserve, botSideReserve) = await this.GetReservesAsync(battle, players).ConfigureAwait(false);
            var sizes = BotGuildWarPlanner.GetSizes(
                1,
                playerSideReserve.Count,
                1,
                botSideReserve.Count(bot => !ReferenceEquals(bot, botMaster)),
                configuration.MinimumWarFighters,
                configuration.MaximumWarFighters);
            botSide.Score.MaximumScore = configuration.GetWarScore(Math.Max(sizes.PlayerSide, sizes.BotSide));

            await acceptAsync().ConfigureAwait(false);
            if (!battle.IsActive)
            {
                return;
            }

            this._battles[battle.Score] = battle;
            botMaster.Battle = battle;
            this._logger.LogInformation(
                "Guild war of '{Player}' against '{Guild}': {PlayerSide} against {BotSide} fighters, {Score} points win.",
                requester.Name,
                battle.Score.FirstGuildName,
                sizes.PlayerSide,
                sizes.BotSide,
                battle.Score.MaximumScore);
            await requester.ShowLocalizedBlueMessageAsync(
                nameof(PlayerMessage.BotGuildWarStartedFormat),
                sizes.PlayerSide,
                sizes.BotSide,
                battle.Score.MaximumScore).ConfigureAwait(false);
        }

        await this.UpdateAsync(configuration, DateTime.UtcNow).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the end of the running wars, and replaces fighters who left the game.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="now">The current time.</param>
    public async ValueTask UpdateAsync(BotGuildConfiguration configuration, DateTime now)
    {
        using var updateLock = await this._updateLock.LockAsync().ConfigureAwait(false);
        var players = await this._gameContext.GetPlayersAsync().ConfigureAwait(false);
        await this.ClearLostRequestsAsync(players).ConfigureAwait(false);
        foreach (var battle in this._battles.Values)
        {
            try
            {
                this.CheckEnd(battle, configuration, now);
                if (battle.IsActive)
                {
                    await this.ReinforceAsync(battle, players, configuration).ConfigureAwait(false);
                    battle.UpdateFighters(players.AsReadOnly(), now);
                }
                else
                {
                    this.Dismiss(battle, players);
                    await ShowResultAsync(battle).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "The guild war against '{Guild}' couldn't be updated.", battle.Score.FirstGuildName);
            }
        }
    }

    /// <summary>
    /// Determines whether the bot can follow the player to the map of the battle like a player would:
    /// with the level, the equipment and the money for the warp.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="rallyPlayer">The human guild master, around whom the battle takes place.</param>
    /// <returns><c>true</c>, if the bot is on the same map or can get there; otherwise, <c>false</c>.</returns>
    internal static bool CanReach(OfflinePlayer bot, Player rallyPlayer)
    {
        if (rallyPlayer.CurrentMap is not { } map || bot.CurrentMap is not { } currentMap)
        {
            return false;
        }

        if (ReferenceEquals(map, currentMap))
        {
            return true;
        }

        if (map.Definition.TryGetRequirementError(bot, out _))
        {
            return false;
        }

        var warps = BotChatPlugIn.GetLegalWarps(bot, map.Definition).Where(warp => warp.Gate is not null).ToList();
        return warps.Count == 0
            ? map.Definition.Number == bot.SelectedCharacter?.CharacterClass?.HomeMap?.Number
            : warps.Any(warp => bot.Money >= warp.Costs);
    }

    /// <summary>
    /// Tells the human guild master who won. The client has its own message for the end of a war,
    /// but it never shows up, because it isn't written into the text which is displayed.
    /// </summary>
    private static async ValueTask ShowResultAsync(BotBattle battle)
    {
        if (!IsInGame(battle.RallyPlayer))
        {
            return;
        }

        var message = battle.Score.Winners is not { } winners
            ? nameof(PlayerMessage.BotGuildWarCancelledFormat)
            : winners == battle.PlayerSide.Team
                ? nameof(PlayerMessage.BotGuildWarWonFormat)
                : nameof(PlayerMessage.BotGuildWarLostFormat);
        await battle.RallyPlayer.ShowLocalizedBlueMessageAsync(
            message,
            battle.PlayerSide.EnemyTeamName,
            battle.PlayerSide.ThisScore,
            battle.PlayerSide.EnemyScore).ConfigureAwait(false);
    }

    private static bool IsInGame(Player player)
        => player.SelectedCharacter is not null && !player.PlayerState.CurrentState.IsDisconnectedOrFinished();

    /// <summary>
    /// Determines whether a bot is free to fight, and gets to the battle by legal means.
    /// </summary>
    private static bool IsAvailable(OfflinePlayer bot, Player rallyPlayer, Func<Player, bool> isComrade)
    {
        return bot.Account?.IsBot == true
               && bot.GuildWarContext is null
               && bot.SiegeOrder is null
               && bot.PlayerState.CurrentState == PlayerState.EnteredWorld
               && bot.IsAlive
               && bot.CurrentMiniGame is null
               && bot.MarketShift is null
               && bot.EventMeeting is null
               && (bot.Party is not { } party || party.PartyList.OfType<Player>().All(member => member is OfflinePlayer || isComrade(member)))
               && CanReach(bot, rallyPlayer);
    }

    /// <summary>
    /// Forgets the request for a war whose other side left the game. Otherwise, the guild master could
    /// never ask for a war again until the next login.
    /// </summary>
    private async ValueTask ClearLostRequestsAsync(IList<Player> players)
    {
        foreach (var player in players)
        {
            if (player.GuildWarContext is { State: GuildWarState.Requested } context
                && !players.Any(other => !ReferenceEquals(other, player) && ReferenceEquals(other.GuildWarContext?.Score, context.Score)))
            {
                player.GuildWarContext = null;
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildDeclinedWarFormat), context.EnemyTeamName).ConfigureAwait(false);
            }
        }
    }

    private void CheckEnd(BotBattle battle, BotGuildConfiguration configuration, DateTime now)
    {
        if (!battle.IsActive)
        {
            return;
        }

        var rallyPlayer = battle.RallyPlayer;
        if (!IsInGame(rallyPlayer) || !ReferenceEquals(rallyPlayer.GuildWarContext, battle.PlayerSide))
        {
            this._logger.LogInformation("The guild war against '{Guild}' is cancelled, because '{Player}' left it.", battle.Score.FirstGuildName, rallyPlayer.Name);
            battle.Score.Cancel();
            return;
        }

        if (battle.Score.IsSuddenDeath)
        {
            battle.SuddenDeathSinceUtc ??= now;
            if (now - battle.SuddenDeathSinceUtc >= MaximumSuddenDeath)
            {
                battle.Score.Cancel();
            }
        }
        else if (now - battle.StartUtc >= TimeSpan.FromMinutes(configuration.MaximumWarMinutes))
        {
            battle.Score.EndByTime();
        }
        else
        {
            // The battle goes on.
        }
    }

    private async ValueTask ReinforceAsync(BotBattle battle, IList<Player> players, BotGuildConfiguration configuration)
    {
        this.ReleaseStrayFighters(battle, players);
        var playerSideFighters = players.Count(player => ReferenceEquals(player.GuildWarContext, battle.PlayerSide));
        var botSideFighters = players.Count(player => ReferenceEquals(player.GuildWarContext, battle.BotSide));
        var (playerSideReserve, botSideReserve) = await this.GetReservesAsync(battle, players).ConfigureAwait(false);
        var sizes = BotGuildWarPlanner.GetSizes(
            playerSideFighters,
            playerSideReserve.Count,
            botSideFighters,
            botSideReserve.Count,
            configuration.MinimumWarFighters,
            configuration.MaximumWarFighters);
        await this.JoinAsync(battle, battle.PlayerSide, playerSideReserve.Take(sizes.PlayerSide - playerSideFighters)).ConfigureAwait(false);
        await this.JoinAsync(battle, battle.BotSide, botSideReserve.Take(sizes.BotSide - botSideFighters)).ConfigureAwait(false);

        // The bots which the player already had in the party are taken into the war by the game itself.
        foreach (var bot in players.OfType<OfflinePlayer>())
        {
            if (bot.Battle is null
                && (ReferenceEquals(bot.GuildWarContext, battle.PlayerSide) || ReferenceEquals(bot.GuildWarContext, battle.BotSide)))
            {
                bot.Battle = battle;
            }
        }

        if (!players.Any(player => ReferenceEquals(player.GuildWarContext, battle.BotSide)))
        {
            this._logger.LogInformation("The guild war against '{Guild}' is cancelled, because no opponent is left.", battle.Score.FirstGuildName);
            battle.Score.Cancel();
        }
    }

    /// <summary>
    /// Lets the bots go which can't follow the battle to another map, so that others take their places.
    /// The masters stay, because the guilds fight in their names.
    /// </summary>
    private void ReleaseStrayFighters(BotBattle battle, IList<Player> players)
    {
        foreach (var bot in players.OfType<OfflinePlayer>())
        {
            if (ReferenceEquals(bot.Battle, battle)
                && !ReferenceEquals(bot, battle.BotMaster)
                && bot.IsAlive
                && bot.PlayerState.CurrentState == PlayerState.EnteredWorld
                && battle.RallyPlayer.CurrentMap is not null
                && !BotPartyHandler.HasHumanCompanion(bot)
                && !CanReach(bot, battle.RallyPlayer))
            {
                bot.GuildWarContext = null;
                bot.Battle = null;
            }
        }
    }

    private async ValueTask JoinAsync(BotBattle battle, GuildWarContext side, IEnumerable<OfflinePlayer> bots)
    {
        foreach (var bot in bots)
        {
            if (!battle.IsActive)
            {
                return;
            }

            if (!BotPartyHandler.HasHumanCompanion(bot))
            {
                await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
            }

            bot.Battle = battle;
            await GuildWarAnswerAction.JoinWarAsync(bot, side).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Brings the bots which could join each side into the game.
    /// </summary>
    /// <returns><c>true</c>, if somebody came.</returns>
    private async ValueTask<bool> BringFightersAsync(BotBattle battle, BotGuildConfiguration configuration)
    {
        if (BotPopulation.Get(this._gameContext) is not { } population)
        {
            return false;
        }

        var playerSideGuilds = await this.GetAlliedGuildsAsync(battle.RallyPlayer).ConfigureAwait(false);
        var botSideGuilds = await this.GetAlliedGuildsAsync(battle.BotMaster).ConfigureAwait(false);
        botSideGuilds.ExceptWith(playerSideGuilds);
        var arrivals = await population.BringGuildMembersAsync(playerSideGuilds, configuration.MaximumWarFighters, GetLevelDifference).ConfigureAwait(false)
                       + await population.BringGuildMembersAsync(botSideGuilds, configuration.MaximumWarFighters, GetLevelDifference).ConfigureAwait(false);
        return arrivals > 0;

        int GetLevelDifference(BotRosterEntry entry) => Math.Abs(entry.Level - battle.RallyPlayer.Level);
    }

    /// <summary>
    /// Gets the bots which could join each side, the ones with the most similar level to the player first.
    /// </summary>
    private async ValueTask<(List<OfflinePlayer> PlayerSide, List<OfflinePlayer> BotSide)> GetReservesAsync(BotBattle battle, IList<Player> players)
    {
        var playerSideGuilds = await this.GetAlliedGuildsAsync(battle.RallyPlayer).ConfigureAwait(false);
        var botSideGuilds = await this.GetAlliedGuildsAsync(battle.BotMaster).ConfigureAwait(false);
        botSideGuilds.ExceptWith(playerSideGuilds);

        return (GetReserve(playerSideGuilds), GetReserve(botSideGuilds));

        List<OfflinePlayer> GetReserve(HashSet<uint> guilds)
            => players.OfType<OfflinePlayer>()
                .Where(bot => bot.GuildStatus is { } guildStatus
                              && guilds.Contains(guildStatus.GuildId)
                              && IsAvailable(bot, battle.RallyPlayer, member => member.GuildStatus is { } memberGuild && guilds.Contains(memberGuild.GuildId)))
                .OrderBy(bot => Math.Abs(bot.Level - battle.RallyPlayer.Level))
                .ToList();
    }

    private async ValueTask<HashSet<uint>> GetAlliedGuildsAsync(Player master)
    {
        if (master.GuildStatus is not { } guildStatus)
        {
            return [];
        }

        var result = (await this._gameContext.GuildServer.GetAllianceGuildsAsync(guildStatus.GuildId).ConfigureAwait(false))
            .Select(guild => guild.Id)
            .ToHashSet();
        result.Add(guildStatus.GuildId);
        return result;
    }

    /// <summary>
    /// Sends the fighters home after the war. The game itself removes the context of each fighter; this
    /// is for the ones which it missed, because they were changing the map or joining at that moment.
    /// </summary>
    private void Dismiss(BotBattle battle, IList<Player> players)
    {
        foreach (var player in players)
        {
            if (ReferenceEquals(player.GuildWarContext?.Score, battle.Score))
            {
                player.GuildWarContext = null;
            }

            if (player is OfflinePlayer bot && ReferenceEquals(bot.Battle, battle))
            {
                bot.Battle = null;
            }
        }

        this._battles.TryRemove(battle.Score, out _);
        this._logger.LogInformation(
            "The guild war of '{PlayerGuild}' against '{BotGuild}' is over with {PlayerScore} : {BotScore}, winner: {Winner}.",
            battle.BotSide.EnemyTeamName,
            battle.PlayerSide.EnemyTeamName,
            battle.PlayerSide.ThisScore,
            battle.BotSide.ThisScore,
            battle.Score.Winners is not { } winners ? "nobody" : winners == battle.PlayerSide.Team ? battle.BotSide.EnemyTeamName : battle.PlayerSide.EnemyTeamName);
    }
}
