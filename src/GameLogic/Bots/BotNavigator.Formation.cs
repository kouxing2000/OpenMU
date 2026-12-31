// <copyright file="BotNavigator.Formation.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.Pathfinding;

/// <content>
/// The part which gives the followers of a leader their places around him, so that they don't all stand on the
/// same spot.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// A follower which stands closer than this to its leader makes room.
    /// </summary>
    private const int MinimumFollowerDistance = 3;

    /// <summary>
    /// A follower which is further away than this from its leader comes back, as long as there is nothing to
    /// fight. In between, it stays where it is.
    /// </summary>
    private const int MaximumFollowerDistance = 5;

    /// <summary>
    /// A follower which stands closer than this to another follower makes room.
    /// </summary>
    private const double CrowdedDistance = 1.5;

    /// <summary>
    /// How long a follower waits before it makes room. Otherwise, a player who walks up to a bot to click on it
    /// would see it walk away at once.
    /// </summary>
    private static readonly TimeSpan MakeRoomDelay = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The places around the leader, one for each other member of a full party.
    /// </summary>
    private static readonly (int X, int Y)[] FormationPlaces = [(-4, 0), (4, 0), (0, -4), (0, 4)];

    /// <summary>
    /// The places which are taken when the own one isn't accessible, e.g. between mountains. The ones which are
    /// closer to the leader than usual are for narrow corridors.
    /// </summary>
    private static readonly (int X, int Y)[][] AlternativePlaces =
    [
        [(-3, -3), (3, 3), (3, -3), (-3, 3)],
        [(-2, 0), (2, 0), (0, -2), (0, 2)],
        [(-1, -1), (1, 1), (1, -1), (-1, 1)],
    ];

    private DateTimeOffset? _tooCloseSinceUtc;
    private Point _leaderPositionWhenTooClose;

    /// <summary>
    /// Gets the place of the bot around its leader.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="leader">The leader.</param>
    /// <returns>The place; the position of the leader, if there is no free ground around him.</returns>
    internal Point GetPlaceAroundLeader(GameMap map, Player leader)
    {
        var center = leader.Position;
        var index = leader.Party?.PartyList
            .Where(member => !ReferenceEquals(member, leader))
            .TakeWhile(member => !ReferenceEquals(member, this._player))
            .Count() ?? 0;
        if (GetPlace(FormationPlaces[index % FormationPlaces.Length]) is { } place)
        {
            return place;
        }

        foreach (var places in AlternativePlaces)
        {
            for (var i = 0; i < places.Length; i++)
            {
                if (GetPlace(places[(index + i) % places.Length]) is { } alternative)
                {
                    return alternative;
                }
            }
        }

        return center;

        Point? GetPlace((int X, int Y) offset)
        {
            // The ground between has to be free, too, because the place could be behind a wall.
            var steps = Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y));
            return Enumerable.Range(1, steps).All(step => IsAccessible(offset.X * step / steps, offset.Y * step / steps))
                ? new Point((byte)(center.X + offset.X), (byte)(center.Y + offset.Y))
                : null;
        }

        bool IsAccessible(int offsetX, int offsetY)
        {
            var x = center.X + offsetX;
            var y = center.Y + offsetY;
            return x is >= 0 and <= byte.MaxValue
                   && y is >= 0 and <= byte.MaxValue
                   && map.Terrain.WalkMap[x, y]
                   && map.Terrain.SafezoneMap[x, y] == map.Terrain.SafezoneMap[center.X, center.Y];
        }
    }

    /// <summary>
    /// Determines whether the bot should go to its own place, because it stands too close to its leader or to
    /// another member of the party for a while. Each step of the leader starts this time again.
    /// </summary>
    private bool ShouldMakeRoom(Player leader, Point place)
    {
        if (leader.IsWalking || !this.IsTooClose(leader, place))
        {
            this._tooCloseSinceUtc = null;
            return false;
        }

        var now = this._timeProvider.GetUtcNow();
        if (this._tooCloseSinceUtc is not { } since || this._leaderPositionWhenTooClose != leader.Position)
        {
            this._tooCloseSinceUtc = now;
            this._leaderPositionWhenTooClose = leader.Position;
            return false;
        }

        return now - since >= MakeRoomDelay;
    }

    private bool IsTooClose(Player leader, Point place)
    {
        if (this._player.Position == place || place == leader.Position)
        {
            return false;
        }

        return this._player.GetDistanceTo(leader.Position) < MinimumFollowerDistance
               || leader.Party?.PartyList
                   .OfType<Player>()
                   .Any(member => !ReferenceEquals(member, this._player)
                                  && ReferenceEquals(member.CurrentMap, this._player.CurrentMap)
                                  && this._player.GetDistanceTo(member.Position) < CrowdedDistance) == true;
    }
}
