// <copyright file="BotGathering.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.Pathfinding;

/// <summary>
/// The order for one bot to stay around a player, as long as this player is on the map. It's given by
/// the <see cref="BotGatheringHandler"/> and carried out by the <see cref="BotNavigator"/>.
/// </summary>
internal sealed class BotGathering
{
    /// <summary>
    /// The number of deaths by monsters within <see cref="DeathWindow"/> after which the bot gives up.
    /// </summary>
    private const int MaximumDeaths = 3;

    private static readonly TimeSpan DeathWindow = TimeSpan.FromMinutes(10);

    private readonly Queue<DateTime> _deaths = new();
    private Point _lastPosition;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotGathering"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map on which the player is.</param>
    /// <param name="mode">Which bots come.</param>
    /// <param name="arriveAtUtc">When the bot sets out.</param>
    public BotGathering(Player player, GameMap map, BotFollowMode mode, DateTime arriveAtUtc)
    {
        this.Player = player;
        this.Map = map;
        this.Mode = mode;
        this.ArriveAtUtc = arriveAtUtc;
        this._lastPosition = player.Position;
    }

    /// <summary>
    /// Gets the player.
    /// </summary>
    public Player Player { get; }

    /// <summary>
    /// Gets the map on which the bot stays.
    /// </summary>
    public GameMap Map { get; }

    /// <summary>
    /// Gets the mode for which the bot was chosen.
    /// </summary>
    public BotFollowMode Mode { get; }

    /// <summary>
    /// Gets or sets the time at which the bot sets out, so that not all of them arrive at once.
    /// </summary>
    public DateTime ArriveAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the time since which the player is gone, or <c>null</c> if it's still on the map.
    /// </summary>
    public DateTime? PlayerLeftUtc { get; set; }

    /// <summary>
    /// Gets a value indicating whether the bot died too often on this map. It doesn't come again, until
    /// the player goes to another map or calls the bots again.
    /// </summary>
    public bool HasGivenUp { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the player is on the map.
    /// </summary>
    public bool IsPlayerPresent => ReferenceEquals(this.Player.CurrentMap, this.Map);

    /// <summary>
    /// Gets the position around which the bot stays: the one of the player, or the last known one.
    /// </summary>
    public Point Position
    {
        get
        {
            if (this.IsPlayerPresent)
            {
                this._lastPosition = this.Player.Position;
            }

            return this._lastPosition;
        }
    }

    /// <summary>
    /// Notes that a monster killed the bot on the map.
    /// </summary>
    /// <param name="map">The map on which the bot died.</param>
    /// <param name="now">The current time.</param>
    public void RegisterMonsterDeath(GameMap map, DateTime now)
    {
        if (!ReferenceEquals(map, this.Map))
        {
            return;
        }

        this._deaths.Enqueue(now);
        while (this._deaths.TryPeek(out var death) && now - death > DeathWindow)
        {
            this._deaths.Dequeue();
        }

        this.HasGivenUp |= this._deaths.Count >= MaximumDeaths;
    }
}
