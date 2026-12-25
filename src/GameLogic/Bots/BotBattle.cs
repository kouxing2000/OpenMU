// <copyright file="BotBattle.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.GuildWar;

/// <summary>
/// The battle of a guild war between a player and the bots: where the bots meet, and whom they march at.
/// All bots of both sides share one instance (see <see cref="Offline.OfflinePlayer.Battle"/>).
/// </summary>
internal sealed class BotBattle
{
    /// <summary>
    /// How long the battle goes on without the <see cref="BotGuildWarHandler"/>, e.g. because the
    /// feature was switched off.
    /// </summary>
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(1);

    private Player[] _playerSideFighters = [];
    private Player[] _botSideFighters = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="BotBattle"/> class.
    /// </summary>
    /// <param name="playerSide">The context of the side of the human guild master.</param>
    /// <param name="botSide">The context of the side of the bot guild.</param>
    /// <param name="rallyPlayer">The human guild master, around whom the battle takes place.</param>
    /// <param name="botMaster">The bot which accepted the war.</param>
    /// <param name="startUtc">The start of the battle.</param>
    public BotBattle(GuildWarContext playerSide, GuildWarContext botSide, Player rallyPlayer, Player botMaster, DateTime startUtc)
    {
        this.PlayerSide = playerSide;
        this.BotSide = botSide;
        this.RallyPlayer = rallyPlayer;
        this.BotMaster = botMaster;
        this.StartUtc = startUtc;
        this.LastUpdateUtc = startUtc;
    }

    /// <summary>
    /// Gets the context of the side of the human guild master.
    /// </summary>
    public GuildWarContext PlayerSide { get; }

    /// <summary>
    /// Gets the context of the side of the bot guild.
    /// </summary>
    public GuildWarContext BotSide { get; }

    /// <summary>
    /// Gets the score which both sides share.
    /// </summary>
    public GuildWarScore Score => this.PlayerSide.Score;

    /// <summary>
    /// Gets the human guild master. The battle takes place on the map on which this player is.
    /// </summary>
    public Player RallyPlayer { get; }

    /// <summary>
    /// Gets the bot which accepted the war.
    /// </summary>
    public Player BotMaster { get; }

    /// <summary>
    /// Gets the start of the battle.
    /// </summary>
    public DateTime StartUtc { get; }

    /// <summary>
    /// Gets or sets the time since which the next kill decides the war, or <c>null</c> if it isn't that far.
    /// </summary>
    public DateTime? SuddenDeathSinceUtc { get; set; }

    /// <summary>
    /// Gets the time at which the fighters were updated the last time.
    /// </summary>
    public DateTime LastUpdateUtc { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the battle goes on.
    /// </summary>
    public bool IsActive => this.PlayerSide.State == GuildWarState.Started && !this.Score.HasEnded;

    /// <summary>
    /// Determines whether nobody takes care of the battle anymore, so that it has to be cancelled by a fighter.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns><c>true</c>, if the battle is abandoned; otherwise, <c>false</c>.</returns>
    public bool IsAbandoned(DateTime now) => now - this.LastUpdateUtc > AbandonedAfter;

    /// <summary>
    /// Updates the fighters of both sides. The bots search their opponents in these lists, instead of
    /// going through all players of the game each time.
    /// </summary>
    /// <param name="players">The players of the game.</param>
    /// <param name="now">The current time.</param>
    public void UpdateFighters(IReadOnlyCollection<Player> players, DateTime now)
    {
        this._playerSideFighters = players.Where(player => ReferenceEquals(player.GuildWarContext, this.PlayerSide)).ToArray();
        this._botSideFighters = players.Where(player => ReferenceEquals(player.GuildWarContext, this.BotSide)).ToArray();
        this.LastUpdateUtc = now;
    }

    /// <summary>
    /// Finds the closest opponent on the map who can be attacked.
    /// </summary>
    /// <param name="fighter">The fighter.</param>
    /// <param name="map">The map.</param>
    /// <returns>The opponent, or <c>null</c> if there is none.</returns>
    public Player? FindNearestOpponent(Player fighter, GameMap map)
    {
        var opponents = ReferenceEquals(fighter.GuildWarContext, this.PlayerSide) ? this._botSideFighters : this._playerSideFighters;
        Player? nearest = null;
        var nearestDistance = double.MaxValue;
        foreach (var opponent in opponents)
        {
            if (!ReferenceEquals(opponent.CurrentMap, map)
                || !BotWarRules.IsAttackableOpponent(fighter, opponent))
            {
                continue;
            }

            var distance = opponent.GetDistanceTo(fighter.Position);
            if (distance < nearestDistance)
            {
                nearest = opponent;
                nearestDistance = distance;
            }
        }

        return nearest;
    }
}
