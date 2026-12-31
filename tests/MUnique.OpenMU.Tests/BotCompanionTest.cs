// <copyright file="BotCompanionTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests for the companions, the bots which are kept ready for the teams of the players.
/// </summary>
[TestFixture]
internal class BotCompanionTest
{
    /// <summary>
    /// Tests that companions are only added to the stages where some are missing.
    /// </summary>
    [Test]
    public void MissingCompanionsAreFoundPerStage()
    {
        Assert.That(BotCompanions.GetStages(0), Is.Empty);
        Assert.That(BotCompanions.GetStages(240), Is.EqualTo(new[] { (1, 50), (51, 100), (101, 200), (201, 240) }));
        Assert.That(BotCompanions.GetStages(400), Is.EqualTo(new[] { (1, 50), (51, 100), (101, 200), (201, 300), (301, 400) }));
        Assert.That(BotCompanions.GetMissing(240, 5, []), Is.EqualTo(new[] { 5, 5, 5, 5 }));
        Assert.That(BotCompanions.GetMissing(100, 5, [1, 5, 9, 20, 50, 51, 100, 101]), Is.EqualTo(new[] { 0, 3 }));
    }

    /// <summary>
    /// Tests that only the accounts with one character per stage count, also after their characters grew.
    /// </summary>
    [Test]
    public void AccountsWithoutStagesAreIgnored()
    {
        Assert.That(BotCompanions.HasStages([(0, 1), (1, 51), (2, 101), (3, 201), (4, 301)]), Is.True);
        Assert.That(BotCompanions.HasStages([(0, 180), (1, 51)]), Is.True);
        Assert.That(BotCompanions.HasStages([(0, 18), (1, 2), (2, 7), (3, 13), (4, 18)]), Is.False);
    }

    /// <summary>
    /// Tests that the levels of the companions are spread over the stage.
    /// </summary>
    [Test]
    public void LevelsAreSpreadOverTheStage()
    {
        Assert.That(BotCompanions.FindEmptiestSection((1, 50), []), Is.EqualTo((1, 10)));
        Assert.That(BotCompanions.FindEmptiestSection((1, 50), [3, 12, 25, 48]), Is.EqualTo((31, 40)));
        Assert.That(BotCompanions.FindEmptiestSection((301, 400), [305, 325, 345, 365]), Is.EqualTo((381, 400)));
        Assert.That(BotCompanions.FindEmptiestSection((201, 202), [201]), Is.EqualTo((202, 202)));
    }

    /// <summary>
    /// Tests that the number of companions doesn't grow forever when they are taken along again and again.
    /// </summary>
    [Test]
    public void NumberOfCompanionsIsLimited()
    {
        Assert.That(BotCompanions.GetMissing(100, 5, Enumerable.Repeat(200, 17).ToList()), Is.EqualTo(new[] { 3, 0 }));
        Assert.That(BotCompanions.GetMissing(100, 5, Enumerable.Repeat(200, 25).ToList()), Is.EqualTo(new[] { 0, 0 }));
    }

    /// <summary>
    /// Tests that each account has different characters for all stages, that there is a healer for each
    /// range of levels, and that they are only generated once.
    /// </summary>
    [Test]
    public async ValueTask AccountsHaveCharactersOfAllStagesAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var generator = await CreateGeneratorAsync(scenario).ConfigureAwait(false);

        var characters = await generator.EnsureCompanionsAsync(200, 10).ConfigureAwait(false);
        Assert.That(characters, Has.Count.EqualTo(30));
        Assert.That(await generator.EnsureCompanionsAsync(200, 10).ConfigureAwait(false), Is.EquivalentTo(characters));

        var bots = await SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);
        Assert.That(bots, Has.All.Matches<OfflinePlayer>(BotCompanions.IsCompanion));
        var stages = BotCompanions.GetStages(200);
        foreach (var account in bots.GroupBy(bot => bot.Account!.LoginName))
        {
            Assert.That(account.Select(bot => (bot.SelectedCharacter!.CharacterClass!.Number, BotBuild.IsSupportElf(bot))), Is.Unique.And.Exactly(3).Items);
            foreach (var bot in account)
            {
                var (minimum, maximum) = stages[bot.SelectedCharacter!.CharacterSlot];
                Assert.That(bot.Level, Is.InRange(minimum, maximum));
            }
        }

        // The sections of the first two stages are 10 levels wide.
        foreach (var section in bots.Where(bot => bot.Level <= 100).GroupBy(bot => (bot.Level - 1) / 10))
        {
            Assert.That(section.Count(), Is.EqualTo(2));
            Assert.That(section.Count(BotBuild.IsSupportElf), Is.EqualTo(1));
        }
    }

    /// <summary>
    /// Tests that the bots get the names of the configuration, if they are valid and suit their gender.
    /// </summary>
    [Test]
    public async ValueTask NamesOfTheConfigurationAreUsedAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        await CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var names = Enumerable.Range(0, 300).Select(i => $"夜{(char)('一' + i)}").ToList();
        var femaleNames = Enumerable.Range(0, 300).Select(i => $"雪{(char)('一' + i)}").ToList();
        scenario.GameContext.Configuration.CharacterNameRegex = "^[a-zA-Z0-9\u4e00-\u9fff]{2,10}$";
        scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration
        {
            CharacterNames = "太长的名字 有_线",
            MaleCharacterNames = string.Join(' ', names),
            FemaleCharacterNames = string.Join(' ', femaleNames),
            CharacterNamesPercent = 100,
        };

        var generator = new BotGenerator(scenario.GameContext, NullLogger.Instance);
        var bots = await SpawnAsync(scenario.GameContext, await generator.EnsureCompanionsAsync(100, 5).ConfigureAwait(false)).ConfigureAwait(false);
        Assert.That(bots.Select(bot => bot.Name), Is.Unique.And.Exactly(10).Items.And.SubsetOf(names.Concat(femaleNames)));
        Assert.That(bots.Where(bot => bot.Name.StartsWith('雪')), Is.EquivalentTo(bots.Where(bot => BotBuild.IsFemale(bot.SelectedCharacter!.CharacterClass!))).And.Not.Empty);
    }

    /// <summary>
    /// Tests that a companion keeps its level until it's in the party of a player.
    /// </summary>
    [Test]
    public async ValueTask CompanionOnlyLearnsWithPlayerAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 10).ConfigureAwait(false);
        var characters = await (await CreateGeneratorAsync(scenario).ConfigureAwait(false)).EnsureCompanionsAsync(20, 1).ConfigureAwait(false);
        var bot = (await SpawnAsync(scenario.GameContext, characters.Take(1)).ConfigureAwait(false)).Single();
        var experience = bot.SelectedCharacter!.Experience;
        await scenario.WarpToAsync(scenario.Configuration.Maps.Single(map => map.Number == 0), 135, 125).ConfigureAwait(false);

        await bot.AddExperienceAsync(10, null).ConfigureAwait(false);
        Assert.That(bot.SelectedCharacter.Experience, Is.EqualTo(experience));

        var team = await BotTeamHandler.FormAsync(scenario.Player, 1).ConfigureAwait(false);
        Assert.That(team.Members, Is.EqualTo(new[] { bot }));
        await bot.AddExperienceAsync(10, null).ConfigureAwait(false);
        Assert.That(bot.SelectedCharacter.Experience, Is.EqualTo(experience + 10));
    }

    /// <summary>
    /// Tests that new companions prefer gear which nobody wears yet, so that a player meets nearly all sets and
    /// most of the weapons in the world.
    /// </summary>
    [Test]
    public async ValueTask CompanionsCoverTheGearAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var generator = await CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(400, 30).ConfigureAwait(false);
        Assert.That(characters, Has.Count.EqualTo(150));

        var configuration = scenario.Configuration;
        using var context = scenario.GameContext.PersistenceContextProvider.CreateNewPlayerContext(configuration);
        var planned = new List<(string Name, List<ItemDefinition> Gear)>();
        foreach (var loginName in characters.Select(character => character.LoginName).Distinct())
        {
            var account = await context.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            foreach (var character in account!.Characters)
            {
                var level = (int)character.Attributes.Single(attribute => attribute.Definition == Stats.Level).Value;
                var pointsPerLevel = (int)character.CharacterClass!.StatAttributes.Single(attribute => attribute.Attribute == Stats.PointsPerLevelUp).BaseValue;
                planned.Add((character.Name, BotGearPlanner.ChooseCandidates(configuration, character.CharacterClass, character.Name, level, (level - 1) * pointsPerLevel).Select(candidate => candidate.Definition).ToList()));
            }
        }

        var classes = configuration.CharacterClasses.Where(characterClass => characterClass.CanGetCreated).SelectMany(characterClass => new[] { characterClass, characterClass.NextGenerationClass }).OfType<CharacterClass>().ToList();
        var reachable = configuration.Items.Where(definition => definition.DropsFromMonsters && definition.DropLevel <= 150 && BotGearPlanner.IsPlannedGear(definition, false) && !BotGearPlanner.IsForOtherHand(definition) && definition.QualifiedCharacters.Any(classes.Contains)).ToList();
        var worn = planned.SelectMany(entry => entry.Gear).ToHashSet();
        var sets = reachable.Where(definition => definition.Group == 8).ToList();
        var weapons = reachable.Where(definition => definition.Group <= BotGearPlanner.LastWeaponGroup).ToList();
        TestContext.Out.WriteLine($"Styles: {string.Join(", ", planned.GroupBy(entry => BotStyle.GetOutfitStyle(entry.Name)).Select(style => $"{style.Key} {style.Count()}"))}");
        TestContext.Out.WriteLine($"Sets: {sets.Count(worn.Contains)} of {sets.Count}; missing: {string.Join(", ", sets.Except(worn).Select(definition => $"{definition.Name} {definition.DropLevel}"))}");
        TestContext.Out.WriteLine($"Weapons: {weapons.Count(worn.Contains)} of {weapons.Count}; missing: {string.Join(", ", weapons.Except(worn).Select(definition => $"{definition.Name} {definition.DropLevel}"))}");
        Assert.That(sets.Count(worn.Contains), Is.GreaterThan(sets.Count * 3 / 4));
        Assert.That(weapons.Count(worn.Contains), Is.GreaterThan(weapons.Count / 2));
    }

    /// <summary>
    /// Creates a generator, and removes the bots of the previous tests, because all scenarios share their accounts.
    /// </summary>
    /// <param name="scenario">The scenario.</param>
    /// <returns>The generator.</returns>
    internal static async ValueTask<BotGenerator> CreateGeneratorAsync(QuestScenario scenario)
    {
        var generator = new BotGenerator(scenario.GameContext, NullLogger.Instance);
        using var context = scenario.GameContext.PersistenceContextProvider.CreateNewContext();
        var characters = (await context.GetAsync<Account>().ConfigureAwait(false)).Where(account => account.IsBot).SelectMany(account => account.Characters).ToList();
        await generator.DeleteAllBotsAsync().ConfigureAwait(false);

        // Unlike the database, the memory keeps the characters of a deleted account. Another bot could get the same name.
        foreach (var character in characters)
        {
            await context.DeleteAsync(character).ConfigureAwait(false);
        }

        return generator;
    }

    /// <summary>
    /// Brings generated companions into the game, but without their intelligence, so that nothing happens at the
    /// same time as the test.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="characters">The characters.</param>
    /// <returns>The bots.</returns>
    internal static async ValueTask<List<BotPlayer>> SpawnAsync(IGameContext gameContext, IEnumerable<(string LoginName, byte Slot)> characters)
    {
        var result = new List<BotPlayer>();
        foreach (var (loginName, slot) in characters)
        {
            var bot = new BotPlayer(gameContext);
            bot.Account = await bot.PersistenceContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await gameContext.AddPlayerAsync(bot).ConfigureAwait(false);
            await bot.SetSelectedCharacterAsync(bot.Account!.Characters.Single(character => character.CharacterSlot == slot)).ConfigureAwait(false);
            await bot.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            result.Add(bot);
        }

        return result;
    }
}
