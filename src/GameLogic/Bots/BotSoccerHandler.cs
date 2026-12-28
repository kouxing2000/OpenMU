// <copyright file="BotSoccerHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.Interfaces;
using Nito.AsyncEx;

/// <summary>
/// Runs the soccer matches between a player and the bots of one game server: it puts the teams together,
/// brings them to the field, and sends everybody back to where they were when the match is over.
/// </summary>
/// <remarks>
/// It's the battle soccer of the game, with its field, ball, score and clock. The difference is that the
/// player doesn't need a guild and nobody has to accept anything.
/// </remarks>
internal sealed class BotSoccerHandler
{
    /// <summary>
    /// The usual number of players per team.
    /// </summary>
    internal const int DefaultTeamSize = 5;

    /// <summary>
    /// The highest number of players per team.
    /// </summary>
    internal const int MaximumTeamSize = 11;

    /// <summary>
    /// The score which wins a match: five goals.
    /// </summary>
    private const byte WinningScore = 100;

    /// <summary>
    /// The name of the opponents, when they have no guild.
    /// </summary>
    private const string DefaultOpponentName = "Evil";

    /// <summary>
    /// The duration of a match. It's shorter than the one between two guilds, as it's just a quick game.
    /// </summary>
    private static readonly TimeSpan MatchDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long a match goes on without a human player on the field.
    /// </summary>
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the next goal may take after the time ran out with a draw, before the match ends without a winner.
    /// </summary>
    private static readonly TimeSpan MaximumSuddenDeath = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long to wait at most until the field is free again after a match.
    /// </summary>
    private static readonly TimeSpan FieldTimeout = TimeSpan.FromSeconds(5);

    private readonly IGameContext _gameContext;
    private readonly ILogger _logger;
    private readonly AsyncLock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BotSoccerHandler"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="logger">The logger.</param>
    public BotSoccerHandler(IGameContext gameContext, ILogger logger)
    {
        this._gameContext = gameContext;
        this._logger = logger;
    }

    /// <summary>
    /// Gets the current match, or <c>null</c> if there is none.
    /// </summary>
    public BotSoccerMatch? Match { get; private set; }

    /// <summary>
    /// Starts a match.
    /// </summary>
    /// <param name="host">The player who wants to play.</param>
    /// <param name="teamSize">The wanted number of players per team.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The result.</returns>
    public async ValueTask<BotSoccerStartResult> StartAsync(Player host, int teamSize, DateTime now)
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (!IsFree(host))
        {
            return BotSoccerStartResult.PlayerIsBusy;
        }

        if (await SoccerGameMap.FindAsync(this._gameContext).ConfigureAwait(false) is not { CurrentBall: not null, Definition.BattleZone: { LeftGoal: not null, RightGoal: not null } } map)
        {
            return BotSoccerStartResult.NoField;
        }

        if (this.Match is not null || map.IsBattleOngoing)
        {
            return BotSoccerStartResult.FieldIsTaken;
        }

        var (redTeam, blueTeam) = await this.PickTeamsAsync(host, teamSize).ConfigureAwait(false);
        if (blueTeam.Count == 0)
        {
            return BotSoccerStartResult.NoOpponents;
        }

        var score = new GuildWarScore
        {
            FirstGuildName = await this.GetGuildNameAsync(host).ConfigureAwait(false) ?? BotGuildConfiguration.DefaultPlayerGuildName,
            SecondGuildName = await this.GetGuildNameAsync(blueTeam[0]).ConfigureAwait(false) ?? DefaultOpponentName,
            MaximumScore = WinningScore,
            AreKillsCounted = false,
        };
        var match = new BotSoccerMatch(host, map, redTeam, blueTeam, score, now);
        map.InitializeBattle();
        this.Match = match;
        await JoinAsync(match, redTeam, new GuildWarContext(GuildWarType.Soccer, score, GuildWarTeam.First, null) { State = GuildWarState.Started }).ConfigureAwait(false);
        await JoinAsync(match, blueTeam, new GuildWarContext(GuildWarType.Soccer, score, GuildWarTeam.Second, null) { State = GuildWarState.Started }).ConfigureAwait(false);
        await map.StartBattleAsync(score, MatchDuration).ConfigureAwait(false);
        this._logger.LogInformation(
            "Soccer match of '{Player}': {RedTeam} against {BlueTeam}.",
            host.Name,
            string.Join(", ", redTeam.Select(player => $"{player.Name} ({player.Level})")),
            string.Join(", ", blueTeam.Select(player => $"{player.Name} ({player.Level})")));
        await ShowToHumansAsync(match, nameof(PlayerMessage.SoccerStartedFormat), redTeam.Count, score.FirstGuildName, score.SecondGuildName, (int)MatchDuration.TotalMinutes).ConfigureAwait(false);
        await ShowToHumansAsync(match, nameof(PlayerMessage.SoccerHowToPlay)).ConfigureAwait(false);
        return BotSoccerStartResult.Success;
    }

    /// <summary>
    /// Ends the current match without a winner.
    /// </summary>
    /// <returns><c>true</c>, if there was a match.</returns>
    public async ValueTask<bool> StopAsync()
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (this.Match is not { } match)
        {
            return false;
        }

        match.Score.Cancel();
        await this.FinishAsync(match).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Announces the goals and checks the end of the current match.
    /// </summary>
    /// <param name="now">The current time.</param>
    public async ValueTask UpdateAsync(DateTime now)
    {
        using var asyncLock = await this._lock.LockAsync().ConfigureAwait(false);
        if (this.Match is not { } match)
        {
            return;
        }

        if (match.IsActive)
        {
            CheckEnd(match, now);
        }

        if (!match.IsActive)
        {
            await this.FinishAsync(match).ConfigureAwait(false);
        }
        else if (match.Goals != match.AnnouncedGoals)
        {
            var isRedGoal = match.Goals.Red > match.AnnouncedGoals.Red;
            match.AnnouncedGoals = match.Goals;
            await ShowToHumansAsync(
                match,
                nameof(PlayerMessage.SoccerGoalFormat),
                isRedGoal ? match.Score.FirstGuildName : match.Score.SecondGuildName,
                match.Goals.Red,
                match.Goals.Blue).ConfigureAwait(false);
        }
        else
        {
            // Nothing happened since the last check.
        }
    }

    /// <summary>
    /// Determines whether the player can go to the field right now.
    /// </summary>
    private static bool IsFree(Player player)
        => player.PlayerState.CurrentState == PlayerState.EnteredWorld
           && player.IsAlive
           && player.CurrentMap is not null
           && player.CurrentMiniGame is null
           && player.GuildWarContext is null
           && player.DuelRoom is null;

    private static async ValueTask JoinAsync(BotSoccerMatch match, IEnumerable<Player> team, GuildWarContext context)
    {
        foreach (var player in team)
        {
            if (player is OfflinePlayer bot)
            {
                if (!BotPartyHandler.HasHumanCompanion(bot))
                {
                    await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
                }

                // The bot goes to the field on its own, see BotNavigator.
                bot.SoccerMatch = match;
            }

            await GuildWarAnswerAction.JoinWarAsync(player, context).ConfigureAwait(false);
            if (player is not OfflinePlayer)
            {
                var place = match.GetKickOffPlace(player);
                await player.WarpToAsync(new ExitGate { Map = match.Map.Definition, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false);
            }
        }
    }

    private static void CheckEnd(BotSoccerMatch match, DateTime now)
    {
        if (match.Players.Any(player => player is not OfflinePlayer
                                        && !player.PlayerState.CurrentState.IsDisconnectedOrFinished()
                                        && ReferenceEquals(player.CurrentMap, match.Map)))
        {
            match.LastHumanUtc = now;
        }

        if (now - match.LastHumanUtc >= AbandonedAfter)
        {
            match.Score.Cancel();
        }
        else if (match.Score.IsSuddenDeath)
        {
            match.SuddenDeathSinceUtc ??= now;
            if (now - match.SuddenDeathSinceUtc >= MaximumSuddenDeath)
            {
                match.Score.Cancel();
            }
        }
        else
        {
            // The match goes on. Its regular end is up to the map.
        }
    }

    private static async ValueTask ShowToHumansAsync(BotSoccerMatch match, string message, params object[] arguments)
    {
        foreach (var player in match.Players.Where(player => player is not OfflinePlayer && !player.PlayerState.CurrentState.IsDisconnectedOrFinished()))
        {
            await player.ShowLocalizedBlueMessageAsync(message, arguments).ConfigureAwait(false);
        }
    }

    private static async ValueTask ReturnAsync(BotSoccerMatch match, Player player)
    {
        if (player.PlayerState.CurrentState.IsDisconnectedOrFinished()
            || !ReferenceEquals(player.CurrentMap, match.Map)
            || match.GetWayBack(player) is not { } gate)
        {
            return;
        }

        if (player.IsAlive)
        {
            await player.WarpToAsync(gate).ConfigureAwait(false);
        }
        else
        {
            await player.RespawnAtAsync(gate).ConfigureAwait(false);
        }
    }

    private async ValueTask FinishAsync(BotSoccerMatch match)
    {
        this.Match = null;
        var (red, blue) = match.Goals;
        var message = match.Score.Winners switch
        {
            GuildWarTeam.First => nameof(PlayerMessage.SoccerWonFormat),
            GuildWarTeam.Second => nameof(PlayerMessage.SoccerLostFormat),
            _ => nameof(PlayerMessage.SoccerCancelledFormat),
        };
        this._logger.LogInformation("The soccer match of '{Player}' is over with {Red} : {Blue}, winner: {Winner}.", match.Host.Name, red, blue, match.Score.Winners?.ToString() ?? "nobody");
        try
        {
            await match.Map.BattleEnd.WaitAsync(FieldTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            this._logger.LogError(ex, "The soccer field wasn't cleared after the match of '{Player}'.", match.Host.Name);
        }

        await ShowToHumansAsync(match, message, red, blue).ConfigureAwait(false);
        foreach (var player in match.Players)
        {
            try
            {
                if (ReferenceEquals(player.GuildWarContext?.Score, match.Score))
                {
                    // The game itself removes the context, unless the player was changing the map at that moment.
                    player.GuildWarContext = null;
                }

                if (player is OfflinePlayer bot)
                {
                    bot.SoccerMatch = null;
                }

                await ReturnAsync(match, player).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "'{Player}' couldn't return from the soccer field.", player.Name);
            }
        }
    }

    private async ValueTask<(List<Player> RedTeam, List<Player> BlueTeam)> PickTeamsAsync(Player host, int teamSize)
    {
        var partyMembers = host.Party?.PartyList.OfType<Player>().Where(member => !ReferenceEquals(member, host) && IsFree(member)).ToList() ?? [];
        await this.BringPlayersAsync(host, Math.Clamp(teamSize, 1, MaximumTeamSize)).ConfigureAwait(false);
        var bots = (await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false))
            .Where(BotPartyHandler.IsAvailable)
            .ToList();
        return BotSoccerTeamPicker.Pick(host, partyMembers, bots, BotCamps.Get(this._gameContext), Math.Clamp(teamSize, 1, MaximumTeamSize));
    }

    /// <summary>
    /// Brings enough bots for both teams into the game: comrades of the player, and the members of one guild of the other camp.
    /// </summary>
    private async ValueTask BringPlayersAsync(Player host, int teamSize)
    {
        if (BotPopulation.Get(this._gameContext) is not { } population)
        {
            return;
        }

        var camps = BotCamps.Get(this._gameContext);
        var ownCamp = camps?.GetCamp(host) ?? BotCamp.Ally;
        var comrades = camps?.GetGuilds(ownCamp) ?? [];
        var opponents = camps?.GetGuilds(ownCamp == BotCamp.Ally ? BotCamp.Enemy : BotCamp.Ally).Where(guild => guild.MemberCount >= teamSize).ToList() ?? [];
        if (comrades.Count == 0 || opponents.Count == 0)
        {
            await population.BringSimilarBotsAsync(host.Level, 2 * teamSize).ConfigureAwait(false);
            return;
        }

        await population.BringGuildMembersAsync(comrades.Select(guild => guild.Id).ToList(), teamSize, GetLevelDifference).ConfigureAwait(false);
        await population.BringGuildMembersAsync([opponents[Rand.NextInt(0, opponents.Count)].Id], teamSize, GetLevelDifference).ConfigureAwait(false);

        int GetLevelDifference(BotRosterEntry entry) => Math.Abs(entry.Level - host.Level);
    }

    private async ValueTask<string?> GetGuildNameAsync(Player player)
        => player.GuildStatus is { } guildStatus && this._gameContext is IGameServerContext { GuildServer: { } guildServer }
            ? (await guildServer.GetGuildAsync(guildStatus.GuildId).ConfigureAwait(false))?.Name
            : null;
}
