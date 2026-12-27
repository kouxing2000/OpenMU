// <copyright file="BotBuildTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests.Offline;

using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// Tests for <see cref="BotBuild"/> and <see cref="BotPartyPolicy"/>.
/// </summary>
[TestFixture]
public class BotBuildTests
{
    /// <summary>
    /// Tests that the build variant is stable for the same character name.
    /// </summary>
    [Test]
    public void GetVariant_IsStablePerName()
    {
        Assert.That(BotBuild.GetVariant("A"), Is.EqualTo(1));
        Assert.That(BotBuild.GetVariant("B"), Is.EqualTo(0));
        Assert.That(BotBuild.GetVariant("A"), Is.EqualTo(BotBuild.GetVariant("A")));
    }

    /// <summary>
    /// Tests that only the energy elf build counts as a support elf.
    /// </summary>
    [Test]
    public void IsSupportElf_OnlyEnergyElf()
    {
        var elf = new CharacterClass { Number = 8 };
        var knight = new CharacterClass { Number = 4 };

        Assert.That(BotBuild.IsSupportElf(elf, "A"), Is.True);
        Assert.That(BotBuild.IsSupportElf(elf, "B"), Is.False);
        Assert.That(BotBuild.IsSupportElf(knight, "A"), Is.False);
        Assert.That(BotBuild.IsSupportElf(null, "A"), Is.False);
        Assert.That(BotBuild.IsSupportElf(elf, null), Is.False);
    }

    /// <summary>
    /// Tests that generations of one class line share a build key.
    /// </summary>
    [Test]
    public void GetBuildKey_NormalizesGenerations()
    {
        var knight = new CharacterClass { Number = 4 };
        var bladeKnight = new CharacterClass { Number = 6 };
        var summoner = new CharacterClass { Number = 20 };
        var bloodySummoner = new CharacterClass { Number = 22 };

        Assert.That(BotBuild.GetBuildKey(bladeKnight, "A"), Is.EqualTo(BotBuild.GetBuildKey(knight, "A")));
        Assert.That(BotBuild.GetBuildKey(knight, "A"), Is.Not.EqualTo(BotBuild.GetBuildKey(knight, "B")));
        Assert.That(BotBuild.GetBuildKey(bloodySummoner, "A"), Is.EqualTo((20, 1)));
        Assert.That(BotBuild.GetBuildKey(summoner, "B"), Is.EqualTo((20, 0)));
    }

    /// <summary>
    /// Tests that each class has two kinds of builds, that hardly any bots of a class spend their points the same way,
    /// and that the shares of every build add up to 100 percent.
    /// </summary>
    [Test]
    public void GetBuildKey_FollowsStatWeights([Values(0, 2, 3, 4, 6, 7, 8, 10, 11, 12, 13, 16, 17, 20, 22, 23, 24, 25)] int classNumber)
    {
        var characterClass = new CharacterClass { Number = (byte)classNumber };
        var names = Enumerable.Range(0, 200).Select(i => $"Bot{i}").ToList();
        var builds = names.Select(name => BotProgression.GetStatWeights(characterClass, name)).ToList();

        Assert.That(names.Select(name => BotBuild.GetBuildKey(characterClass, name)).Distinct().Count(), Is.EqualTo(2));
        Assert.That(builds.Select(build => string.Join(' ', build.Select(weight => $"{weight.Stat.Designation}{weight.Weight}"))).Distinct().Count(), Is.GreaterThan(100));
        Assert.That(builds, Has.All.Matches<IReadOnlyList<(AttributeDefinition Stat, int Weight)>>(build => build.Sum(weight => weight.Weight) == 100));
        Assert.That(builds, Has.All.Matches<IReadOnlyList<(AttributeDefinition Stat, int Weight)>>(build => build[0].Weight >= 29 && build.All(weight => weight.Weight > 0)));
        Assert.That(BotProgression.GetStatWeights(characterClass, "Bot1"), Is.EqualTo(BotProgression.GetStatWeights(characterClass, "Bot1")));
    }

    /// <summary>
    /// Tests that an elf who heals always spends most of her points for energy, whatever else she likes.
    /// </summary>
    [Test]
    public void SupportElvesPreferEnergy()
    {
        var elf = new CharacterClass { Number = BotClassNumbers.FairyElfNumber };
        var builds = Enumerable.Range(0, 200)
            .Select(i => $"Bot{i}")
            .Where(name => BotBuild.IsSupportElf(elf, name))
            .Select(name => BotProgression.GetStatWeights(elf, name));
        Assert.That(builds, Is.Not.Empty.And.All.Matches<IReadOnlyList<(AttributeDefinition Stat, int Weight)>>(build => build[0].Stat == Stats.BaseEnergy && build[0].Weight > 50));
    }

    /// <summary>
    /// Tests that more than half of the bots wear sets, and about a quarter combines different parts.
    /// </summary>
    [Test]
    public void OutfitStylesAreSpreadAsWanted()
    {
        var styles = Enumerable.Range(0, 2000).Select(i => BotStyle.GetOutfitStyle($"Bot{i}")).ToList();
        Assert.That(styles.Count(style => style == BotOutfitStyle.Set) / 2000.0, Is.EqualTo(0.6).Within(0.05));
        Assert.That(styles.Count(style => style == BotOutfitStyle.Mixed) / 2000.0, Is.EqualTo(0.25).Within(0.05));
    }

    /// <summary>
    /// Tests the party count estimate of the party policy.
    /// </summary>
    [Test]
    public void EstimatePartyCount_MatchesPolicy()
    {
        Assert.That(BotPartyPolicy.EstimatePartyCount(0), Is.EqualTo(0));
        Assert.That(BotPartyPolicy.EstimatePartyCount(50), Is.EqualTo(14));
    }

    /// <summary>
    /// Tests that the wanted variant follows the support flag.
    /// </summary>
    [Test]
    public void WantedVariant_MatchesSupportFlag()
    {
        Assert.That(BotBuild.WantedVariant(true), Is.EqualTo(1));
        Assert.That(BotBuild.WantedVariant(false), Is.EqualTo(0));
    }
}
