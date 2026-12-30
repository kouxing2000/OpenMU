// <copyright file="GateAndStatueDamageTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.NPC;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests the <see cref="Stats.GateAndStatueDamageBonus"/>, which is set by the Potion of Bless.
/// </summary>
[TestFixture]
public class GateAndStatueDamageTest
{
    /// <summary>
    /// Verifies that the bonus raises the damage of attacks on castle gates and statues only.
    /// </summary>
    /// <param name="kind">The kind of the attacked object.</param>
    /// <param name="expectedDamage">The expected damage, which is 1000 without the bonus.</param>
    [TestCase(NpcObjectKind.Gate, 1200)]
    [TestCase(NpcObjectKind.Statue, 1200)]
    [TestCase(NpcObjectKind.Monster, 1000)]
    [TestCase(NpcObjectKind.Destructible, 1000)]
    public async Task BonusCountsForGatesAndStatuesAsync(NpcObjectKind kind, int expectedDamage)
    {
        var attacker = await CreateAttackerAsync().ConfigureAwait(false);
        var target = await CreateTargetAsync(attacker, kind).ConfigureAwait(false);

        var hitInfo = await attacker.CalculateDamageAsync(target, null, false).ConfigureAwait(false);

        Assert.That(hitInfo.HealthDamage, Is.EqualTo(expectedDamage).Within(1));
    }

    /// <summary>
    /// Verifies that the bonus doesn't count against other players.
    /// </summary>
    [Test]
    public async Task BonusDoesNotCountForPlayersAsync()
    {
        var attacker = await CreateAttackerAsync().ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);

        var hitInfo = await attacker.CalculateDamageAsync(target, null, false).ConfigureAwait(false);

        Assert.That(hitInfo.HealthDamage + hitInfo.ShieldDamage, Is.LessThanOrEqualTo(1001));
    }

    private static async ValueTask<Player> CreateAttackerAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var attributes = attacker.Attributes!;
        foreach (var attribute in new[] { Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg })
        {
            // The values which the character has on its own don't matter.
            attributes.AddElement(new SimpleElement(1000 - attributes[attribute], AggregateType.AddFinal), attribute);
        }

        attributes.AddElement(new SimpleElement(1_000_000, AggregateType.AddRaw), Stats.AttackRatePvm);
        attributes.AddElement(new SimpleElement(1_000_000, AggregateType.AddRaw), Stats.AttackRatePvp);
        attributes.AddElement(new SimpleElement(0.2f, AggregateType.AddRaw), Stats.GateAndStatueDamageBonus);
        return attacker;
    }

    private static async ValueTask<IAttackable> CreateTargetAsync(Player attacker, NpcObjectKind kind)
    {
        var map = await attacker.GameContext.GetMapAsync(0).ConfigureAwait(false);
        var definition = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 277, ObjectKind = kind };
        foreach (var (attribute, value) in new[] { (Stats.Level, 1f), (Stats.MaximumHealth, 1_000_000f) })
        {
            definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = attribute, Value = value });
        }

        var target = new Destructible(
            new BasicModel.MonsterSpawnArea { MonsterDefinition = definition, GameMap = map!.Definition, Quantity = 1 },
            definition,
            map,
            null,
            NullDropGenerator.Instance,
            attacker.GameContext.PlugInManager);
        target.Initialize();
        return target;
    }
}
