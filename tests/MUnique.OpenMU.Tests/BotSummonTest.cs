// <copyright file="BotSummonTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests that the elves among the bots learn to summon monsters, and do it when they hunt.
/// </summary>
[TestFixture]
internal class BotSummonTest
{
    private const short AssassinSkill = 32;
    private const short AssassinMonster = 21;

    /// <summary>
    /// Tests that an elf only buys the orb for the strongest monster which it has the energy for, and learns the skill at once.
    /// It buys nothing without enough energy.
    /// </summary>
    /// <param name="energy">The energy of the elf.</param>
    /// <param name="expectedSkill">The number of the skill which it should learn; 0, if none.</param>
    [TestCase(80, 0)]
    [TestCase(100, 30)]
    [TestCase(200, AssassinSkill)]
    [TestCase(400, 36)]
    public async ValueTask ElfBuysTheBestOrbAsync(int energy, int expectedSkill)
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var elf = await CreateElfAsync(scenario, energy).ConfigureAwait(false);
        OfferAllOrbs(scenario);

        await BotOutfitter.SupplyAsync(elf).ConfigureAwait(false);

        Assert.That(GetSummonSkills(elf), Is.EqualTo(expectedSkill == 0 ? [] : new[] { expectedSkill }));
        Assert.That(elf.Inventory!.Items.Any(IsOrb), Is.False);
        Assert.That(BotOutfitter.FindNextMerchant(elf), Is.Null);
    }

    /// <summary>
    /// Tests that an elf with more energy than before learns the skill for a stronger monster, but never one for a weaker monster.
    /// </summary>
    [Test]
    public async ValueTask ElfOnlyWantsStrongerMonstersAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var elf = await CreateElfAsync(scenario, 235).ConfigureAwait(false);
        await LearnAsync(elf, AssassinSkill).ConfigureAwait(false);
        var orb = scenario.Configuration.Items.Single(IsOrb);

        var wanted = Enumerable.Range(0, 7)
            .Where(level => BotSkillHandler.WantsSkillItem(elf, new Item { Definition = orb, Level = (byte)level, Durability = 1 }));

        Assert.That(wanted, Is.EqualTo(new[] { 3 }), "The monster of level 2 is known, and the ones above 3 need more energy.");
    }

    /// <summary>
    /// Tests that an elf summons the strongest monster when there is something to fight, pays for it, and doesn't
    /// summon again as long as it has one.
    /// </summary>
    [Test]
    public async ValueTask ElfSummonsWhenItHuntsAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var elf = await CreateElfAsync(scenario, 200).ConfigureAwait(false);
        await LearnAsync(elf, 30, AssassinSkill, 36).ConfigureAwait(false);
        await GoHuntingAsync(scenario, elf).ConfigureAwait(false);
        var mana = elf.Attributes![Stats.CurrentMana] = 300;
        var handler = new SummonHandler(elf, new BotMuHelperSettings());

        Assert.That(await handler.PerformSummonAsync(() => false).ConfigureAwait(false), Is.True);
        Assert.That(elf.Summon, Is.Null, "There is nothing to fight.");

        Assert.That(await handler.PerformSummonAsync(() => true).ConfigureAwait(false), Is.False);
        var monster = elf.Summon!.Value.Item1;
        Assert.That(monster.Definition.Number, Is.EqualTo(AssassinMonster), "It hasn't enough energy for the strongest one.");
        Assert.That(monster.SummonedBy, Is.SameAs(elf));
        Assert.That(elf.CurrentMap!.GetAttackablesInRange(elf.Position, 5), Does.Contain(monster));
        Assert.That(elf.Attributes[Stats.CurrentMana], Is.EqualTo(mana - 110));

        Assert.That(await handler.PerformSummonAsync(() => true).ConfigureAwait(false), Is.True);
        Assert.That(elf.Summon!.Value.Item1, Is.SameAs(monster));
        await elf.RemoveSummonAsync().ConfigureAwait(false);
        Assert.That(await handler.PerformSummonAsync(() => true).ConfigureAwait(false), Is.True);
        Assert.That(elf.Summon, Is.Null, "It waits a moment before it summons the next one.");
    }

    /// <summary>
    /// Tests that the fight goes on when an elf can't summon: without the mana, the skill, or in the safezone.
    /// </summary>
    [Test]
    public async ValueTask NothingHappensWhenElfCannotSummonAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var elf = await CreateElfAsync(scenario, 200).ConfigureAwait(false);
        await GoHuntingAsync(scenario, elf).ConfigureAwait(false);
        elf.Attributes![Stats.CurrentMana] = 300;
        await AssertNothingHappensAsync("It doesn't know how.").ConfigureAwait(false);

        await LearnAsync(elf, AssassinSkill).ConfigureAwait(false);
        elf.Attributes[Stats.CurrentMana] = 109;
        await AssertNothingHappensAsync("It has not enough mana.").ConfigureAwait(false);

        elf.Attributes[Stats.CurrentMana] = 300;
        await GoToSafezoneAsync(scenario, elf).ConfigureAwait(false);
        await AssertNothingHappensAsync("It is in the safezone.").ConfigureAwait(false);

        async ValueTask AssertNothingHappensAsync(string reason)
        {
            Assert.That(await new SummonHandler(elf, new BotMuHelperSettings()).PerformSummonAsync(() => true).ConfigureAwait(false), Is.True, reason);
            Assert.That(elf.Summon, Is.Null, reason);
        }
    }

    /// <summary>
    /// Tests that an elf sends its monster away in town, but keeps it where it hunts.
    /// </summary>
    [Test]
    public async ValueTask ElfDismissesItsMonsterInTownAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var elf = await CreateElfAsync(scenario, 200).ConfigureAwait(false);
        await LearnAsync(elf, AssassinSkill).ConfigureAwait(false);
        await GoHuntingAsync(scenario, elf).ConfigureAwait(false);
        elf.Attributes![Stats.CurrentMana] = 300;
        var handler = new SummonHandler(elf, new BotMuHelperSettings());
        await handler.PerformSummonAsync(() => true).ConfigureAwait(false);
        var monster = elf.Summon!.Value.Item1;

        await handler.DismissIfUnwantedAsync().ConfigureAwait(false);
        Assert.That(elf.Summon?.Item1, Is.SameAs(monster));

        await GoToSafezoneAsync(scenario, elf).ConfigureAwait(false);
        await handler.DismissIfUnwantedAsync().ConfigureAwait(false);
        Assert.That(elf.Summon, Is.Null);
        Assert.That(elf.CurrentMap!.GetAttackablesInRange(elf.Position, 20), Does.Not.Contain(monster));
    }

    private static bool IsOrb(ItemDefinition definition) => definition is { Group: 12, Number: 11 };

    private static bool IsOrb(Item item) => IsOrb(item.Definition!);

    private static IEnumerable<int> GetSummonSkills(Player elf)
        => elf.SkillList!.Skills.Where(entry => entry.Skill!.SkillType == SkillType.SummonMonster).Select(entry => (int)entry.Skill!.Number);

    private static async ValueTask<BotPlayer> CreateElfAsync(QuestScenario scenario, int energy)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(100).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);

        // The ones with enough energy know how to summon since they were created.
        var elf = bots.First(bot => bot.SelectedCharacter!.CharacterClass!.Number == BotClassNumbers.FairyElfNumber && !GetSummonSkills(bot).Any());
        await elf.DrainPendingBotActionsAsync().ConfigureAwait(false);
        elf.Attributes![Stats.BaseEnergy] = energy;
        Assert.That(elf.Attributes[Stats.TotalEnergy], Is.EqualTo(energy));
        return elf;
    }

    private static async ValueTask LearnAsync(Player elf, params short[] skillNumbers)
    {
        foreach (var number in skillNumbers)
        {
            await elf.SkillList!.AddLearnedSkillAsync(elf.GameContext.Configuration.Skills.Single(skill => skill.Number == number)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The default merchants only sell the orbs for the weaker monsters.
    /// </summary>
    private static void OfferAllOrbs(QuestScenario scenario)
    {
        var orb = scenario.Configuration.Items.Single(IsOrb);
        var store = scenario.Configuration.Monsters.First(monster => monster is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore.Items.Count: > 0 }).MerchantStore!;
        for (byte level = 0; level <= 6; level++)
        {
            store.Items.Add(new Persistence.BasicModel.Item { Definition = orb, Level = level, Durability = 1, ItemSlot = (byte)(200 + level) });
        }
    }

    private static ValueTask GoHuntingAsync(QuestScenario scenario, Player elf) => WarpAsync(scenario, elf, false);

    private static ValueTask GoToSafezoneAsync(QuestScenario scenario, Player elf) => WarpAsync(scenario, elf, true);

    private static async ValueTask WarpAsync(QuestScenario scenario, Player elf, bool isSafezone)
    {
        var lorencia = scenario.Configuration.Maps.Single(map => map.Number == 0);
        var terrain = (await scenario.GameContext.GetMapAsync(0).ConfigureAwait(false))!.Terrain;
        var (x, y) = Enumerable.Range(30, 200)
            .SelectMany(column => Enumerable.Range(30, 200).Select(row => (X: (byte)column, Y: (byte)row)))
            .First(point => Enumerable.Range(-3, 7).All(dx => Enumerable.Range(-3, 7).All(dy =>
                terrain.WalkMap[point.X + dx, point.Y + dy] && terrain.SafezoneMap[point.X + dx, point.Y + dy] == isSafezone)));
        await elf.WarpToAsync(new ExitGate { Map = lorencia, X1 = x, X2 = x, Y1 = y, Y2 = y }).ConfigureAwait(false);
        Assert.That(elf.IsAtSafezone(), Is.EqualTo(isSafezone));
    }
}
