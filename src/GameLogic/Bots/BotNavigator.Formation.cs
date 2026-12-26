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
    /// A follower which stands closer than this to its leader or to another follower makes room.
    /// </summary>
    private const double CrowdedDistance = 1.5;

    /// <summary>
    /// The places around the leader, one for each other member of a full party.
    /// </summary>
    private static readonly (int X, int Y)[] FormationPlaces = [(-2, 0), (2, 0), (0, -2), (0, 2)];

    /// <summary>
    /// The places which are taken when the own one isn't accessible, e.g. in a narrow corridor.
    /// </summary>
    private static readonly (int X, int Y)[] AlternativePlaces = [(-1, -1), (1, 1), (1, -1), (-1, 1)];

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

        for (var i = 0; i < AlternativePlaces.Length; i++)
        {
            if (GetPlace(AlternativePlaces[(index + i) % AlternativePlaces.Length]) is { } alternative)
            {
                return alternative;
            }
        }

        return center;

        Point? GetPlace((int X, int Y) offset)
        {
            // The ground between has to be free, too, because the place could be behind a wall.
            return IsAccessible(offset.X, offset.Y) && IsAccessible(offset.X / 2, offset.Y / 2)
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
    /// another member of the party. As long as the leader walks, it doesn't matter.
    /// </summary>
    private bool ShouldMakeRoom(Player leader, Point place)
    {
        if (leader.IsWalking || this._player.Position == place || place == leader.Position)
        {
            return false;
        }

        return leader.Party?.PartyList
            .OfType<Player>()
            .Any(member => !ReferenceEquals(member, this._player)
                           && ReferenceEquals(member.CurrentMap, this._player.CurrentMap)
                           && this._player.GetDistanceTo(member.Position) < CrowdedDistance) == true;
    }
}
