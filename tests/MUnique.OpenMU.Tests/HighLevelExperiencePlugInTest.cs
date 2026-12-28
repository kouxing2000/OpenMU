// <copyright file="HighLevelExperiencePlugInTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Persistence.InMemory;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Tests for the <see cref="HighLevelExperiencePlugIn"/>.
/// </summary>
[TestFixture]
public class HighLevelExperiencePlugInTest
{
    private const int MaximumLevel = 400;

    private static readonly long[] OriginalTable = Enumerable.Range(0, MaximumLevel + 2)
        .Select(level => GetBaseExperience(level) + (level < 256 ? 0 : 1000L * (level - 247) * (level - 256) * (level - 256)))
        .ToArray();

    /// <summary>
    /// Tests that each level takes as many kills as if the extra experience didn't exist.
    /// </summary>
    /// <param name="level">The level.</param>
    [TestCase(1)]
    [TestCase(254)]
    [TestCase(255)]
    [TestCase(256)]
    [TestCase(300)]
    [TestCase(399)]
    public void RemovesExtraExperience(int level)
    {
        const double experiencePerKill = 1000;
        var multiplier = HighLevelExperiencePlugIn.GetMultiplier(OriginalTable, level, 0);

        var kills = (OriginalTable[level + 1] - OriginalTable[level]) / (experiencePerKill * multiplier);

        Assert.That(kills, Is.EqualTo((GetBaseExperience(level + 1) - GetBaseExperience(level)) / experiencePerKill).Within(0.001));
    }

    /// <summary>
    /// Tests that a level takes longer when a part of the extra experience remains.
    /// </summary>
    [Test]
    public void KeepsShareOfExtraExperience()
    {
        const int level = 350;
        var required = OriginalTable[level + 1] - OriginalTable[level];
        var baseExperience = GetBaseExperience(level + 1) - GetBaseExperience(level);

        var multiplier = HighLevelExperiencePlugIn.GetMultiplier(OriginalTable, level, 25);

        Assert.That(required / multiplier, Is.EqualTo(baseExperience + ((required - baseExperience) / 4.0)).Within(0.001));
    }

    /// <summary>
    /// Tests that nothing changes up to level 255, at the end of the table, and for a server with a flatter formula.
    /// </summary>
    [Test]
    public void DoesNothingWithoutExtraExperience()
    {
        var flatTable = Enumerable.Range(0, MaximumLevel + 2).Select(level => level * 1000L).ToArray();

        Assert.That(Enumerable.Range(1, 254).Select(level => HighLevelExperiencePlugIn.GetMultiplier(OriginalTable, level, 0)), Is.All.EqualTo(1));
        Assert.That(HighLevelExperiencePlugIn.GetMultiplier(OriginalTable, OriginalTable.Length - 1, 0), Is.EqualTo(1));
        Assert.That(HighLevelExperiencePlugIn.GetMultiplier(flatTable, 300, 0), Is.EqualTo(1));
    }

    /// <summary>
    /// Tests that the plugin raises the experience of a character with a high level, but neither with the default
    /// configuration nor for master experience.
    /// </summary>
    /// <param name="percent">The configured share of the extra experience.</param>
    /// <param name="isMasterExperience">If set to <c>true</c>, master experience is gained.</param>
    /// <param name="isRaised">If set to <c>true</c>, more experience is expected.</param>
    [TestCase(0, false, true)]
    [TestCase(100, false, false)]
    [TestCase(0, true, false)]
    public async ValueTask RaisesExperienceOfHighLevelsAsync(int percent, bool isMasterExperience, bool isRaised)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(CreateGameContext()).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 350;
        var plugIn = new HighLevelExperiencePlugIn { Configuration = new HighLevelExperienceConfiguration { ExtraExperiencePercent = percent } };
        var args = new ExperienceCalculationArgs(Mock.Of<IAttackable>(), isMasterExperience, 1000);

        await plugIn.CalculateExperienceAsync(player, args).ConfigureAwait(false);

        Assert.That(args.Experience, isRaised ? Is.GreaterThan(8000) : Is.EqualTo(1000));
    }

    private static long GetBaseExperience(long level) => level == 0 ? 0 : 10 * (level + 8) * (level - 1) * (level - 1);

    private static GameContext CreateGameContext()
    {
        var configuration = PlayerTestHelper.CreateGameConfiguration();
        configuration.MaximumLevel = MaximumLevel;
        var mapInitializer = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(configuration, new InMemoryPersistenceContextProvider(), mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }
}
