// <copyright file="BotCompanionTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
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
    /// Tests that companions are only added to the ranges of levels where some are missing.
    /// </summary>
    [Test]
    public void MissingCompanionsAreFoundPerRange()
    {
        Assert.That(BotCompanions.GetMissing(0, []), Is.Empty);
        Assert.That(BotCompanions.GetMissing(50, []), Is.EqualTo(new[] { (1, 20, 5), (21, 40, 5), (41, 50, 5) }));
        Assert.That(BotCompanions.GetMissing(40, [1, 5, 9, 20, 20, 21, 40, 41, 300]), Is.EqualTo(new[] { (21, 40, 3) }));
    }

    /// <summary>
    /// Tests that the number of companions doesn't grow forever when they are taken along again and again.
    /// </summary>
    [Test]
    public void NumberOfCompanionsIsLimited()
    {
        Assert.That(BotCompanions.GetMissing(40, Enumerable.Repeat(200, 17).ToList()), Is.EqualTo(new[] { (1, 20, 3) }));
        Assert.That(BotCompanions.GetMissing(40, Enumerable.Repeat(200, 20).ToList()), Is.Empty);
    }

    /// <summary>
    /// Tests that the companions of a range are of different classes, including a healer, and that they are only
    /// generated once.
    /// </summary>
    [Test]
    public async ValueTask CompanionsOfEachRangeAreDifferentAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var generator = await CreateGeneratorAsync(scenario).ConfigureAwait(false);

        var characters = await generator.EnsureCompanionsAsync(40).ConfigureAwait(false);
        Assert.That(characters, Has.Count.EqualTo(10));
        Assert.That(await generator.EnsureCompanionsAsync(40).ConfigureAwait(false), Is.EquivalentTo(characters));

        var bots = await SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);
        Assert.That(bots, Has.All.Matches<OfflinePlayer>(BotCompanions.IsCompanion));
        foreach (var range in bots.GroupBy(bot => (bot.Level - 1) / BotCompanions.LevelsPerRange))
        {
            Assert.That(range.Select(bot => bot.SelectedCharacter!.CharacterClass!.Number), Is.Unique.And.Exactly(5).Items);
            Assert.That(range.Count(BotBuild.IsSupportElf), Is.EqualTo(1));
        }
    }

    /// <summary>
    /// Tests that a companion keeps its level until it's in the party of a player.
    /// </summary>
    [Test]
    public async ValueTask CompanionOnlyLearnsWithPlayerAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 10).ConfigureAwait(false);
        var characters = await (await CreateGeneratorAsync(scenario).ConfigureAwait(false)).EnsureCompanionsAsync(20).ConfigureAwait(false);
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
    /// Creates a generator, and removes the bots of the previous tests, because all scenarios share their accounts.
    /// </summary>
    /// <param name="scenario">The scenario.</param>
    /// <returns>The generator.</returns>
    internal static async ValueTask<BotGenerator> CreateGeneratorAsync(QuestScenario scenario)
    {
        var generator = new BotGenerator(scenario.GameContext, NullLogger.Instance);
        await generator.DeleteAllBotsAsync().ConfigureAwait(false);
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
