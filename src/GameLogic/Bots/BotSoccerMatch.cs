// <copyright file="BotSoccerMatch.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.ComponentModel;
using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// A soccer match between the team of a player and a team of bots. All bots of both teams share one
/// instance (see <see cref="OfflinePlayer.SoccerMatch"/>).
/// </summary>
/// <remarks>
/// The first team is the red one: it defends the left goal and shoots at the right one.
/// </remarks>
internal sealed class BotSoccerMatch
{
    /// <summary>
    /// How long the bots wait after each goal, so that everybody can take the own place.
    /// </summary>
    internal static readonly TimeSpan KickOffDelay = TimeSpan.FromSeconds(4);

    /// <summary>
    /// How long the bots wait at the start, until the clients of the players have loaded the map.
    /// </summary>
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(10);

    private readonly Rectangle _leftGoal;
    private readonly Rectangle _rightGoal;
    private readonly Dictionary<Player, (GameMapDefinition Map, Point Position)> _origins = new();
    private int _goals;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotSoccerMatch"/> class.
    /// </summary>
    /// <param name="host">The player who started the match.</param>
    /// <param name="map">The map with the field.</param>
    /// <param name="redTeam">The team of the player.</param>
    /// <param name="blueTeam">The team of the opponents.</param>
    /// <param name="score">The score.</param>
    /// <param name="now">The current time.</param>
    public BotSoccerMatch(Player host, SoccerGameMap map, IReadOnlyList<Player> redTeam, IReadOnlyList<Player> blueTeam, GuildWarScore score, DateTime now)
    {
        this.Host = host;
        this.Map = map;
        this.RedTeam = redTeam;
        this.BlueTeam = blueTeam;
        this.Score = score;
        this._leftGoal = map.Definition.BattleZone?.LeftGoal ?? throw new ArgumentException("The map has no goals.", nameof(map));
        this._rightGoal = map.Definition.BattleZone?.RightGoal ?? throw new ArgumentException("The map has no goals.", nameof(map));
        this.StartUtc = now;
        this.LastHumanUtc = now;
        this.KickOffUtc = now + StartDelay;
        score.PropertyChanged += this.OnScoreChanged;
        foreach (var player in this.Players.Where(player => player.CurrentMap is not null))
        {
            this._origins[player] = (player.CurrentMap!.Definition, player.Position);
        }
    }

    /// <summary>
    /// Gets the player who started the match.
    /// </summary>
    public Player Host { get; }

    /// <summary>
    /// Gets the map with the field.
    /// </summary>
    public SoccerGameMap Map { get; }

    /// <summary>
    /// Gets the team of the player.
    /// </summary>
    public IReadOnlyList<Player> RedTeam { get; }

    /// <summary>
    /// Gets the team of the opponents.
    /// </summary>
    public IReadOnlyList<Player> BlueTeam { get; }

    /// <summary>
    /// Gets the players of both teams.
    /// </summary>
    public IEnumerable<Player> Players => this.RedTeam.Concat(this.BlueTeam);

    /// <summary>
    /// Gets the score.
    /// </summary>
    public GuildWarScore Score { get; }

    /// <summary>
    /// Gets the start of the match.
    /// </summary>
    public DateTime StartUtc { get; }

    /// <summary>
    /// Gets the time from which on the bots play the ball.
    /// </summary>
    public DateTime KickOffUtc { get; private set; }

    /// <summary>
    /// Gets or sets the time at which a human player was on the field the last time.
    /// </summary>
    public DateTime LastHumanUtc { get; set; }

    /// <summary>
    /// Gets or sets the time since which the next goal decides the match, or <c>null</c> if it isn't that far.
    /// </summary>
    public DateTime? SuddenDeathSinceUtc { get; set; }

    /// <summary>
    /// Gets or sets the goals of both teams which the players were already told about.
    /// </summary>
    public (int Red, int Blue) AnnouncedGoals { get; set; }

    /// <summary>
    /// Gets the goals of both teams.
    /// </summary>
    public (int Red, int Blue) Goals
        => (this.Score.FirstGuildScore / SoccerGameMap.PointsPerGoal, this.Score.SecondGuildScore / SoccerGameMap.PointsPerGoal);

    /// <summary>
    /// Gets a value indicating whether the match goes on.
    /// </summary>
    public bool IsActive => !this.Score.HasEnded;

    /// <summary>
    /// Gets the ball.
    /// </summary>
    public SoccerBall? Ball => this.Map.CurrentBall;

    /// <summary>
    /// Gets the goal which the team of the player defends.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The goal.</returns>
    public Rectangle GetOwnGoal(Player player) => this.IsRed(player) ? this._leftGoal : this._rightGoal;

    /// <summary>
    /// Gets the goal at which the team of the player shoots.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The goal.</returns>
    public Rectangle GetTargetGoal(Player player) => this.IsRed(player) ? this._rightGoal : this._leftGoal;

    /// <summary>
    /// Gets the place of the player for the kick-off.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The place.</returns>
    public Point GetKickOffPlace(Player player)
    {
        var team = this.GetTeam(player);
        var index = Enumerable.Range(0, team.Count).First(i => ReferenceEquals(team[i], player));
        return BotSoccerTactics.GetKickOffPlace(this.Map.Terrain.AIgrid, this.GetOwnGoal(player), this.GetTargetGoal(player), index, this.IsKeeper(player));
    }

    /// <summary>
    /// Gets the place to which the bot should go, or <c>null</c> if it should go for the ball.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="ball">The position of the ball.</param>
    /// <returns>The place, or <c>null</c>.</returns>
    public Point? GetPlaceWithoutBall(Player bot, Point ball)
    {
        var (grid, ownGoal, targetGoal) = (this.Map.Terrain.AIgrid, this.GetOwnGoal(bot), this.GetTargetGoal(bot));
        if (this.IsKeeper(bot))
        {
            return BotSoccerTactics.GetDistanceToGoal(ball, ownGoal) <= BotSoccerTactics.KeeperRange
                ? null
                : BotSoccerTactics.GetKeeperPlace(grid, ball, ownGoal, targetGoal);
        }

        // Only the bots are assigned. What the human players do is up to them, so nobody waits for them.
        var team = this.GetTeam(bot);
        var fieldPlayers = team
            .Where(player => player is OfflinePlayer { IsAlive: true } && !this.IsKeeper(player) && ReferenceEquals(player.CurrentMap, this.Map))
            .OrderBy(player => BotSoccerTactics.GetSteps(player.Position, ball))
            .ToList();
        var rank = fieldPlayers.IndexOf(bot);
        var chasers = BotSoccerTactics.GetChaserCount(team.Count);
        return rank < chasers
            ? null
            : BotSoccerTactics.GetSupportPlace(grid, ball, ownGoal, targetGoal, rank - chasers);
    }

    /// <summary>
    /// Gets the place where the player was before the match.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The place, or <c>null</c> if it isn't known.</returns>
    public ExitGate? GetWayBack(Player player)
        => this._origins.TryGetValue(player, out var origin)
            ? new ExitGate { Map = origin.Map, X1 = origin.Position.X, X2 = origin.Position.X, Y1 = origin.Position.Y, Y2 = origin.Position.Y }
            : null;

    private IReadOnlyList<Player> GetTeam(Player player) => this.IsRed(player) ? this.RedTeam : this.BlueTeam;

    private bool IsRed(Player player) => this.RedTeam.Contains(player);

    /// <summary>
    /// Determines whether the player is the goalkeeper: the last bot of a team which has at least three players.
    /// </summary>
    private bool IsKeeper(Player player)
    {
        var team = this.GetTeam(player);
        return team.Count > 2 && player is OfflinePlayer && ReferenceEquals(team[^1], player);
    }

    private void OnScoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        var goals = this.Goals.Red + this.Goals.Blue;
        if (goals != this._goals)
        {
            this._goals = goals;
            this.KickOffUtc = DateTime.UtcNow + KickOffDelay;
        }
    }
}
