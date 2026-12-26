// <copyright file="BotSiegeField.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.CastleSiege.NPC;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Knows the way through the castle: the lines of gates from the outside to the inside, the entrance to
/// the hall behind the last one, and the crown with its switches in the hall.
/// </summary>
internal sealed class BotSiegeField
{
    /// <summary>
    /// How far away from a gate places are looked for.
    /// </summary>
    private const int GateRange = 9;

    /// <summary>
    /// How far away from the crown or a switch places are looked for.
    /// </summary>
    private const int HallRange = 5;

    /// <summary>
    /// The number of rows behind the position of a gate which it blocks, too.
    /// </summary>
    private const int GateDepth = 2;

    /// <summary>
    /// How far a camp reaches from its center.
    /// </summary>
    private const int CampRadius = 2;

    private readonly GameMapDefinition _map;
    private readonly BotMapRegions _regions;
    private readonly bool[,] _walkMap;
    private readonly int _hallRegion;
    private readonly int _outward;
    private readonly ConcurrentDictionary<(Point Center, bool? IsOutside), IReadOnlyList<Point>> _places = new();

    private BotSiegeField(GameMapDefinition map, IReadOnlyList<IReadOnlyList<Point>> gateLines, EnterGate hallEntrance, IReadOnlyList<Point> switches, Point crown, int outward)
    {
        this._map = map;
        this._regions = BotMapRegions.Get(map);
        this._walkMap = new GameMapTerrain(map).WalkMap;
        this._outward = outward;
        this.GateLines = gateLines;
        this.HallEntrance = hallEntrance;
        this.Switches = switches;
        this.Crown = crown;
        this._hallRegion = this._regions.GetRegion(GetCenter(hallEntrance.TargetGate!));
        this.EntrancePlace = Enumerable.Range(hallEntrance.X1, hallEntrance.X2 - hallEntrance.X1 + 1)
            .SelectMany(x => Enumerable.Range(hallEntrance.Y1, hallEntrance.Y2 - hallEntrance.Y1 + 1).Select(y => new Point((byte)x, (byte)y)))
            .First(place => this._walkMap[place.X, place.Y]);
    }

    /// <summary>
    /// Gets the positions of the gates, line by line, beginning with the outermost one. To get further,
    /// one gate of each line has to be destroyed.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Point>> GateLines { get; }

    /// <summary>
    /// Gets the gate behind the last line which leads into the hall with the crown.
    /// </summary>
    public EnterGate HallEntrance { get; }

    /// <summary>
    /// Gets a walkable place on the <see cref="HallEntrance"/>.
    /// </summary>
    public Point EntrancePlace { get; }

    /// <summary>
    /// Gets the positions of the two switches of the crown.
    /// </summary>
    public IReadOnlyList<Point> Switches { get; }

    /// <summary>
    /// Gets the position of the crown.
    /// </summary>
    public Point Crown { get; }

    /// <summary>
    /// Creates the field from the configuration of the castle siege.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The field, or <c>null</c> if the configuration lacks something which is needed for a siege.</returns>
    public static BotSiegeField? TryCreate(CastleSiegeConfiguration configuration)
    {
        if (configuration is not { CastleSiegeMapDefinition: { } map, AttackRespawnArea: { } attackArea, DefenseRespawnArea: not null })
        {
            return null;
        }

        var gates = GetPositions(CastleSiegeGate.MonsterNumber).ToList();
        var switches = GetPositions(CastleSiegeSwitch.FirstMonsterNumber).Take(1).Concat(GetPositions(CastleSiegeSwitch.SecondMonsterNumber).Take(1)).ToList();
        var crowns = GetPositions(CastleSiegeCrown.MonsterNumber).ToList();
        if (gates.Count == 0 || switches.Count != 2 || crowns.Count == 0)
        {
            return null;
        }

        // There are other gates within the map, e.g. the one which leads out of the hall.
        var hallEntrance = map.EnterGates
            .Where(gate => gate.TargetGate?.Map?.Number == map.Number)
            .MinBy(gate => GetDistance(GetCenter(gate.TargetGate!), crowns[0]));
        if (hallEntrance is null)
        {
            return null;
        }

        // Every gate of the map is horizontal, so the ones at the same height are one line.
        var outside = (attackArea.Y1 + attackArea.Y2) / 2;
        var lines = gates
            .GroupBy(gate => gate.Y)
            .OrderBy(line => Math.Abs(line.Key - outside))
            .Select(line => (IReadOnlyList<Point>)line.OrderBy(gate => gate.X).ToList())
            .ToList();
        return new BotSiegeField(map, lines, hallEntrance, switches, crowns[0], Math.Sign(outside - lines[0][0].Y));

        IEnumerable<Point> GetPositions(short monsterNumber)
            => configuration.NpcDefinitions
                .Where(definition => definition.MonsterDefinition?.Number == monsterNumber)
                .OrderBy(definition => definition.InstanceId)
                .Select(definition => new Point(definition.SpawnX, definition.SpawnY));
    }

    /// <summary>
    /// Gets the distance between two points as it counts for the range of an attack.
    /// </summary>
    /// <param name="point">The one point.</param>
    /// <param name="other">The other point.</param>
    /// <returns>The distance.</returns>
    public static int GetDistance(Point point, Point other) => Math.Max(Math.Abs(point.X - other.X), Math.Abs(point.Y - other.Y));

    /// <summary>
    /// Determines whether the position is in the hall with the crown.
    /// </summary>
    /// <param name="position">The position.</param>
    /// <returns><c>true</c>, if it's in the hall; otherwise, <c>false</c>.</returns>
    public bool IsInHall(Point position) => this._regions.GetRegion(position) == this._hallRegion;

    /// <summary>
    /// Determines whether the position is on the outer side of the gate, from which the attackers come.
    /// </summary>
    /// <param name="position">The position.</param>
    /// <param name="gate">The position of the gate.</param>
    /// <returns><c>true</c>, if it's on the outer side; otherwise, <c>false</c>.</returns>
    public bool IsOutside(Point position, Point gate) => (position.Y - gate.Y) * this._outward > 0;

    /// <summary>
    /// Gets a place at a gate.
    /// </summary>
    /// <param name="gate">The position of the gate.</param>
    /// <param name="isOutside">Whether the place should be on the outer side of the gate.</param>
    /// <param name="minimum">The least distance to the gate.</param>
    /// <param name="maximum">The highest distance to the gate.</param>
    /// <param name="index">The number of the bot, so that not everybody stands at the same place.</param>
    /// <returns>The place.</returns>
    public Point GetPlaceAtGate(Point gate, bool isOutside, int minimum, int maximum, int index)
        => Pick(this.GetPlaces(gate, isOutside), gate, minimum, maximum, index);

    /// <summary>
    /// Gets the camp of one side, where it respawns while it fights for a gate.
    /// </summary>
    /// <param name="gate">The position of the gate.</param>
    /// <param name="isOutside">Whether the camp should be on the outer side of the gate.</param>
    /// <param name="distance">The number of steps from the camp to the gate.</param>
    /// <param name="wing">The wing on which the camp should be: a negative number for the one with the lower
    /// coordinates, a positive one for the other, and 0 for straight in front of the gate.</param>
    /// <returns>The camp, or <c>null</c> if there is no room for it.</returns>
    public ExitGate? GetCamp(Point gate, bool isOutside, int distance, int wing = 0)
    {
        var steps = this.GetSteps(gate, isOutside, distance + CampRadius);
        if (steps.Count == 0)
        {
            return null;
        }

        var roomy = steps.Keys
            .Where(place => Enumerable.Range(-CampRadius, (2 * CampRadius) + 1).All(x => Enumerable.Range(-CampRadius, (2 * CampRadius) + 1)
                .All(y => steps.ContainsKey(new Point((byte)(place.X + x), (byte)(place.Y + y))))))
            .ToList();
        var radius = roomy.Count > 0 ? CampRadius : 0;
        var place = (roomy.Count > 0 ? roomy : steps.Keys.ToList())
            .OrderBy(place => Math.Abs(steps[place] - distance))
            .ThenBy(place => wing == 0 ? Math.Abs(place.X - gate.X) : -Math.Sign(wing) * place.X)
            .ThenBy(place => place.Y)
            .First();
        return new ExitGate
        {
            Map = this._map,
            X1 = (byte)(place.X - radius),
            X2 = (byte)(place.X + radius),
            Y1 = (byte)(place.Y - radius),
            Y2 = (byte)(place.Y + radius),
        };
    }

    /// <summary>
    /// Gets a place in the hall.
    /// </summary>
    /// <param name="center">The position of the crown or one of the switches.</param>
    /// <param name="minimum">The least distance to it.</param>
    /// <param name="maximum">The highest distance to it.</param>
    /// <param name="index">The number of the bot, so that not everybody stands at the same place.</param>
    /// <returns>The place.</returns>
    public Point GetPlaceInHall(Point center, int minimum, int maximum, int index)
        => Pick(this._places.GetOrAdd((center, null), _ => this.FindPlaces(center, HallRange, this.IsInHall)), center, minimum, maximum, index);

    private static Point GetCenter(ExitGate gate) => new((byte)((gate.X1 + gate.X2) / 2), (byte)((gate.Y1 + gate.Y2) / 2));

    private static Point Pick(IReadOnlyList<Point> places, Point center, int minimum, int maximum, int index)
    {
        var suitable = places.Where(place => GetDistance(place, center) is var distance && distance >= minimum && distance <= maximum).ToList();
        if (suitable.Count == 0)
        {
            return places.Count > 0 ? places[0] : center;
        }

        return suitable[index % suitable.Count];
    }

    private IReadOnlyList<Point> GetPlaces(Point gate, bool isOutside)
        => this._places.GetOrAdd((gate, isOutside), _ => this.FindPlaces(gate, GateRange, place => this.IsBesideGate(place, gate, isOutside)));

    /// <summary>
    /// Gets the number of steps from a gate to the places on one side of it.
    /// </summary>
    private Dictionary<Point, int> GetSteps(Point gate, bool isOutside, int maximum)
    {
        var result = new Dictionary<Point, int>();
        if (this.GetPlaces(gate, isOutside) is not [var start, ..])
        {
            return result;
        }

        result.Add(start, 0);
        var queue = new Queue<Point>([start]);
        while (queue.TryDequeue(out var place))
        {
            var next = result[place] + 1;
            if (next > maximum)
            {
                break;
            }

            for (var y = Math.Max(0, place.Y - 1); y <= Math.Min(byte.MaxValue, place.Y + 1); y++)
            {
                for (var x = Math.Max(0, place.X - 1); x <= Math.Min(byte.MaxValue, place.X + 1); x++)
                {
                    var neighbor = new Point((byte)x, (byte)y);
                    if (this._walkMap[x, y] && this.IsBesideGate(neighbor, gate, isOutside) && result.TryAdd(neighbor, next))
                    {
                        queue.Enqueue(neighbor);
                    }
                }
            }
        }

        return result;
    }

    private bool IsBesideGate(Point place, Point gate, bool isOutside)
    {
        var rows = (place.Y - gate.Y) * this._outward;
        return isOutside
            ? rows > (this._outward > 0 ? GateDepth - 1 : 0)
            : rows < (this._outward > 0 ? 0 : 1 - GateDepth);
    }

    /// <summary>
    /// Finds the places around a center, the closest ones first. They are connected with each other within the
    /// range, so nobody ends up behind a wall.
    /// </summary>
    private List<Point> FindPlaces(Point center, int range, Func<Point, bool> isSuitable)
    {
        var suitable = new HashSet<Point>();
        for (var y = Math.Max(0, center.Y - range); y <= Math.Min(byte.MaxValue, center.Y + range); y++)
        {
            for (var x = Math.Max(0, center.X - range); x <= Math.Min(byte.MaxValue, center.X + range); x++)
            {
                var place = new Point((byte)x, (byte)y);
                if (this._walkMap[x, y] && isSuitable(place))
                {
                    suitable.Add(place);
                }
            }
        }

        if (suitable.Count == 0)
        {
            return [];
        }

        var result = new List<Point> { suitable.MinBy(place => place.EuclideanDistanceTo(center)) };
        suitable.Remove(result[0]);
        for (var i = 0; i < result.Count; i++)
        {
            var neighbors = suitable.Where(place => GetDistance(place, result[i]) == 1).ToList();
            suitable.ExceptWith(neighbors);
            result.AddRange(neighbors);
        }

        return result.OrderBy(place => GetDistance(place, center)).ThenBy(place => place.EuclideanDistanceTo(center)).ToList();
    }
}
