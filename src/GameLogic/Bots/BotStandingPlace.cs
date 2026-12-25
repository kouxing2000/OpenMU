// <copyright file="BotStandingPlace.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Finds places around a player at which many bots can stand without getting in each other's way.
/// </summary>
internal static class BotStandingPlace
{
    /// <summary>
    /// The number of tiles which are tried per search radius.
    /// </summary>
    private const int AttemptsPerRadius = 60;

    /// <summary>
    /// How often the search radius is doubled, e.g. to get out of a big town.
    /// </summary>
    private const int MaximumExpansions = 3;

    /// <summary>
    /// The least distance between two bots.
    /// </summary>
    private const int MinimumDistanceBetweenBots = 2;

    /// <summary>
    /// Finds a random place around a position from which this position can be reached by walking.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="center">The position, usually the one of a player.</param>
    /// <param name="minimumDistance">The least distance to the position.</param>
    /// <param name="maximumDistance">The highest distance to the position. It's exceeded when there's no such place.</param>
    /// <param name="mayBeInSafezone">Whether the place may be in a safezone.</param>
    /// <param name="takenPlaces">The places at which other bots stand.</param>
    /// <returns>The place, or <c>null</c> if none was found.</returns>
    public static Point? TryFind(GameMap map, Point center, int minimumDistance, int maximumDistance, bool mayBeInSafezone, IReadOnlyCollection<Point>? takenPlaces = null)
    {
        var regions = BotMapRegions.Get(map.Definition);
        var centerRegion = regions.GetRegion(center);
        var radius = maximumDistance;
        for (var expansion = 0; expansion <= MaximumExpansions; expansion++, radius *= 2)
        {
            for (var attempt = 0; attempt < AttemptsPerRadius; attempt++)
            {
                var x = center.X + Rand.NextInt(-radius, radius + 1);
                var y = center.Y + Rand.NextInt(-radius, radius + 1);
                if (x is < 0 or > byte.MaxValue || y is < 0 or > byte.MaxValue)
                {
                    continue;
                }

                var place = new Point((byte)x, (byte)y);
                var distance = place.EuclideanDistanceTo(center);
                if (distance >= minimumDistance
                    && distance <= radius
                    && map.Terrain.WalkMap[x, y]
                    && (mayBeInSafezone || !map.Terrain.SafezoneMap[x, y])
                    && (centerRegion == 0 || regions.GetRegion(place) == centerRegion)
                    && takenPlaces?.Any(taken => taken.EuclideanDistanceTo(place) < MinimumDistanceBetweenBots) != true)
                {
                    return place;
                }
            }
        }

        return null;
    }
}
