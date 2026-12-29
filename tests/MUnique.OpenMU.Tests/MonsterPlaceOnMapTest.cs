// <copyright file="MonsterPlaceOnMapTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.Pathfinding;
using MonsterAttribute = MUnique.OpenMU.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = MUnique.OpenMU.Persistence.BasicModel.MonsterDefinition;
using MonsterSpawnArea = MUnique.OpenMU.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// Tests that a monster can be found where it stands, after it didn't reach the target of its walk. The map registers
/// a walking monster at its target already. When it stays registered there, no area skill can hit it.
/// </summary>
[TestFixture]
public class MonsterPlaceOnMapTest
{
    /// <summary>
    /// The start of the walk. The map keeps its objects in areas of 8 x 8 tiles, so it's another area than the one of the target.
    /// </summary>
    private static readonly Point Start = new(37, 98);

    private static readonly Point Target = new(41, 98);

    /// <summary>
    /// Tests that a monster is found where it was stopped, e.g. because it was frozen or stunned.
    /// </summary>
    [Test]
    public async Task StoppedMonsterIsFoundAsync()
    {
        var (map, monster) = await CreateWalkingMonsterAsync().ConfigureAwait(false);

        await monster.StopWalkingAsync().ConfigureAwait(false);

        AssertIsFound(map, monster, monster.Position);
    }

    /// <summary>
    /// Tests that a monster is found where it was pushed to, while it was walking.
    /// </summary>
    [Test]
    public async Task PushedMonsterIsFoundAsync()
    {
        var (map, monster) = await CreateWalkingMonsterAsync().ConfigureAwait(false);
        var place = new Point(36, 98);

        await monster.MoveAsync(place).ConfigureAwait(false);

        AssertIsFound(map, monster, place);
    }

    private static void AssertIsFound(GameMap map, Monster monster, Point place)
    {
        Assert.Multiple(() =>
        {
            Assert.That(monster.Position, Is.EqualTo(place));
            Assert.That(map.GetAttackablesInRange(place, 1), Has.Member(monster));
            Assert.That(map.GetAttackablesInRange(Target, 1), Has.No.Member(monster));
        });
    }

    private static async Task<(GameMap Map, Monster Monster)> CreateWalkingMonsterAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var terrain = new byte[ushort.MaxValue + 3];
        var map = new GameMap(new Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), TerrainData = terrain }, TimeSpan.FromMinutes(1), 8);
        var definition = new MonsterDefinition
        {
            Id = Guid.NewGuid(),
            ObjectKind = NpcObjectKind.Monster,
            MoveDelay = TimeSpan.FromHours(1),
        };
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1 });
        var spawnArea = new MonsterSpawnArea
        {
            MonsterDefinition = definition,
            GameMap = map.Definition,
            X1 = Start.X,
            X2 = Start.X,
            Y1 = Start.Y,
            Y2 = Start.Y,
            Quantity = 1,
        };
        var monster = new Monster(
            spawnArea,
            definition,
            map,
            NullDropGenerator.Instance,
            new Mock<INpcIntelligence>().Object,
            gameContext.PlugInManager,
            gameContext.PathFinderPool);
        monster.Initialize();
        await map.AddAsync(monster).ConfigureAwait(false);

        var steps = Enumerable.Range(Start.X, Target.X - Start.X)
            .Select(x => new WalkingStep(new Point((byte)x, Start.Y), new Point((byte)(x + 1), Start.Y), Direction.South))
            .ToArray();
        await monster.WalkToAsync(Target, steps).ConfigureAwait(false);
        Assert.That(monster.IsWalking, Is.True);
        return (map, monster);
    }
}
