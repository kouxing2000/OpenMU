// <copyright file="StatNamesTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

/// <summary>
/// Tests for the <see cref="StatNames"/>, and for the commands which use them.
/// </summary>
[TestFixture]
internal class StatNamesTest
{
    private static readonly TestCaseData[] KnownNames =
    [
        new(Stats.BaseStrength, new[] { "str", "STR", "strength", "力量", "fuerza", "força" }),
        new(Stats.BaseAgility, new[] { "agi", "Agility", "敏捷", "agilidad", "agilidade" }),
        new(Stats.BaseVitality, new[] { "vit", "vitality", "体力", "vitalidad", "vitalidade" }),
        new(Stats.BaseEnergy, new[] { "ene", "energy", "智力", "energía", "energia" }),
        new(Stats.BaseLeadership, new[] { "cmd", "command", "统率", "mando", "comando" }),
    ];

    /// <summary>
    /// Verifies that the stats are found by their abbreviations and by their names in all languages.
    /// </summary>
    /// <param name="attribute">The expected stat attribute.</param>
    /// <param name="names">The names of the stat.</param>
    [TestCaseSource(nameof(KnownNames))]
    public void StatIsFoundByItsNames(AttributeDefinition attribute, string[] names)
    {
        Assert.Multiple(() =>
        {
            foreach (var name in names)
            {
                Assert.That(StatNames.Find(name), Is.EqualTo(attribute), name);
            }
        });
    }

    /// <summary>
    /// Verifies that other texts are no stats.
    /// </summary>
    /// <param name="name">The unknown name.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("力")]
    [TestCase("防御")]
    [TestCase("100")]
    public void UnknownNameIsNotFound(string? name)
    {
        Assert.That(StatNames.Find(name), Is.Null);
    }

    /// <summary>
    /// Verifies that the points are spent on the stat of the command, no matter in which language it is named.
    /// </summary>
    /// <param name="command">The command.</param>
    [TestCase("/add vit 10")]
    [TestCase("/add 体力 10")]
    [TestCase("/add vitalidad 10")]
    public async ValueTask AddCommandSpendsPointsAsync(string command)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.LevelUpPoints = 15;
        var vitality = player.Attributes![Stats.BaseVitality];
        var strength = player.Attributes[Stats.BaseStrength];

        await new AddStatChatCommandPlugIn().HandleCommandAsync(player, command).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.BaseVitality], Is.EqualTo(vitality + 10));
        Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(strength));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(5));
    }
}
