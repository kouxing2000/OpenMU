// <copyright file="BotPlace.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// The part of a map on which a player is: all which can be reached from there on foot, e.g. one floor of the
/// Lost Tower.
/// </summary>
/// <param name="Map">The map.</param>
/// <param name="Region">The region of the map (see <see cref="BotMapRegions"/>), or 0 for the whole map.</param>
internal sealed record BotPlace(GameMap Map, int Region)
{
    /// <summary>
    /// The distance to a spawn area in which its monsters are looked for.
    /// </summary>
    private const int SpawnRange = BotMuHelperSettings.DefaultHuntingRange;

    private const int GroundAttempts = 20;

    /// <summary>
    /// Creates the place of a player.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="position">The position of the player.</param>
    /// <returns>The place.</returns>
    public static BotPlace Create(GameMap map, Point position) => new(map, BotMapRegions.Get(map.Definition).GetRegion(position));

    /// <summary>
    /// Determines whether a position belongs to this place.
    /// </summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="position">The position.</param>
    /// <returns><c>true</c>, if it does; otherwise, <c>false</c>.</returns>
    public bool Contains(short? mapNumber, Point position)
        => mapNumber == this.Map.Definition.Number
           && this.IsInRegion(position);

    /// <summary>
    /// Gets the level of the strongest monster which lives here.
    /// </summary>
    /// <returns>The level, or 0 if there are no monsters.</returns>
    public int GetHighestMonsterLevel()
        => this.GetHuntingGrounds()
            .Select(area => (int)(area.MonsterDefinition!.Attributes.FirstOrDefault(attribute => attribute.AttributeDefinition == Stats.Level)?.Value ?? 0))
            .DefaultIfEmpty()
            .Max();

    /// <summary>
    /// Finds a random place among the monsters, where a bot could have been hunting for a while.
    /// </summary>
    /// <returns>The position, or <c>null</c> if there are no monsters.</returns>
    public Point? FindHuntingGround()
    {
        var areas = this.GetHuntingGrounds();
        for (var attempt = 0; attempt < GroundAttempts && areas.Count > 0; attempt++)
        {
            var area = areas[Rand.NextInt(0, areas.Count)];
            var center = new Point(
                (byte)Rand.NextInt(Math.Min(area.X1, area.X2), Math.Max(area.X1, area.X2) + 1),
                (byte)Rand.NextInt(Math.Min(area.Y1, area.Y2), Math.Max(area.Y1, area.Y2) + 1));
            if (BotStandingPlace.TryFind(this.Map, center, 0, SpawnRange, false) is { } position
                && this.Contains(this.Map.Definition.Number, position))
            {
                return position;
            }
        }

        return null;
    }

    private bool IsInRegion(Point position)
    {
        // A bot may stand at the edge of the walkable ground, which belongs to no region.
        var region = this.Region == 0 ? 0 : BotMapRegions.Get(this.Map.Definition).GetRegion(position);
        return region == 0 || region == this.Region;
    }

    private List<MonsterSpawnArea> GetHuntingGrounds()
    {
        var regions = BotMapRegions.Get(this.Map.Definition);
        return this.Map.Definition.MonsterSpawns
            .Where(area => area is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition.ObjectKind: NpcObjectKind.Monster }
                           && (this.Region == 0 || regions.IsAreaWithin(area, [this.Region], 2 * SpawnRange, SpawnRange)))
            .ToList();
    }
}
