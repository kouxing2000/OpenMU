// <copyright file="BotChoicesTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests that a bot follows its <see cref="BotChoices"/> when it goes shopping the next time, and that it's content then.
/// </summary>
[TestFixture]
internal class BotChoicesTest
{
    private readonly List<string> _names = [];

    /// <summary>
    /// The choices are found by the name, so they have to be forgotten after the test.
    /// </summary>
    [TearDown]
    public void ForgetChoices()
    {
        this._names.ForEach(name => BotChoices.Set(name, null));
        this._names.Clear();
    }

    /// <summary>
    /// Tests that a bot changes into the set which it wants, if its points allow it.
    /// </summary>
    [Test]
    public async ValueTask FavoriteSetIsBoughtAsync()
    {
        await using var scenario = await CreateScenarioAsync().ConfigureAwait(false);
        var (choosers, followers) = (0, 0);
        foreach (var bot in await this.CreateCompanionsAsync(scenario).ConfigureAwait(false))
        {
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            var other = BotGearPlanner.GetChoosableSets(scenario.Configuration, bot.SelectedCharacter!.CharacterClass!, bot.Name, BotSkillProgressionPlugIn.GetGearRequirementLevel(bot))
                .FirstOrDefault(part => GetArmor(bot).All(item => item.Definition!.Number != part.Number) && GetArmor(bot).Count > 0);
            if (other is null)
            {
                continue;
            }

            choosers++;
            var canWear = BotOutfitter.CanWearSet(bot, other);
            BotChoices.Set(bot.Name, new BotChoices { Outfit = BotOutfitStyle.Set, FavoriteSet = other.Number });
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            if (canWear)
            {
                Assert.That(GetArmor(bot).Select(item => item.Definition!.Number), Is.All.EqualTo(other.Number).Or.Matches<short>(_ => GetArmor(bot).Any(BotJewelryHandler.IsPrecious)), bot.Name);
            }

            if (GetArmor(bot).All(item => item.Definition!.Number == other.Number))
            {
                followers++;

                // An elf who lives for her energy has kept some points for her armor, and spent them on this set.
                Assert.That(canWear || BotBuild.IsPureSupporter(bot), Is.True, bot.Name);
                Assert.That(BotOutfitter.CanWearSet(bot, other), Is.True, bot.Name);
                Assert.That(await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false), Is.Zero, "It's content now.");
            }
        }

        TestContext.Out.WriteLine($"{followers} of {choosers} wear another set now.");
        Assert.That(choosers, Is.GreaterThan(3));
        Assert.That(followers, Is.GreaterThan(choosers / 4), "The others need more points.");
    }

    /// <summary>
    /// Tests that a fighter with two weapons only takes a shield when it changes its mind.
    /// </summary>
    [Test]
    public async ValueTask ShieldReplacesSecondWeaponAsync()
    {
        await using var scenario = await CreateScenarioAsync().ConfigureAwait(false);
        var fighters = (await this.CreateCompanionsAsync(scenario).ConfigureAwait(false))
            .Where(bot => bot.Level > 50 && BotBuild.GetLine(bot.SelectedCharacter!.CharacterClass!) == BotClassNumbers.DarkKnightNumber)
            .Take(5)
            .ToList();
        Assert.That(fighters, Is.Not.Empty);
        foreach (var bot in fighters)
        {
            foreach (var slot in new[] { InventoryConstants.LeftHandSlot, InventoryConstants.RightHandSlot })
            {
                if (bot.Inventory!.GetItem(slot) is { } old)
                {
                    await bot.DestroyInventoryItemAsync(old).ConfigureAwait(false);
                }

                var sword = bot.PersistenceContext.CreateNew<Item>();
                sword.Definition = scenario.Configuration.Items.Single(definition => definition is { Group: 0, Number: 0 });
                sword.Durability = sword.Definition.Durability;
                Assert.That(await bot.Inventory.AddItemAsync(slot, sword).ConfigureAwait(false), Is.True);
            }

            BotChoices.Set(bot.Name, new BotChoices { TwoWeapons = true });
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            Assert.That(GetGroup(bot, InventoryConstants.RightHandSlot), Is.Not.EqualTo(BotGearPlanner.ShieldGroup));

            if (GetGroup(bot, InventoryConstants.RightHandSlot) is null)
            {
                continue; // It bought a two-handed weapon.
            }

            BotChoices.Set(bot.Name, new BotChoices { TwoWeapons = false });
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            Assert.That(GetGroup(bot, InventoryConstants.RightHandSlot), Is.EqualTo(BotGearPlanner.ShieldGroup));
            Assert.That(GetGroup(bot, InventoryConstants.LeftHandSlot), Is.LessThan(BotGearPlanner.ShieldGroup));
            Assert.That(await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false), Is.Zero, "It's content now.");
        }
    }

    /// <summary>
    /// Tests that a bot exchanges the jewelry which doesn't have the option it wants, once.
    /// </summary>
    [Test]
    public async ValueTask JewelryIsExchangedAsync()
    {
        await using var scenario = await CreateScenarioAsync().ConfigureAwait(false);
        var bot = (await this.CreateCompanionsAsync(scenario).ConfigureAwait(false)).MaxBy(b => b.Level)!;
        foreach (var attribute in BotJewelryHandler.GetChoosableOptions(scenario.Configuration).Select(option => option.PowerUpDefinition!.TargetAttribute!))
        {
            BotChoices.Set(bot.Name, new BotChoices { JewelryAttribute = attribute.Id });
            await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);
            var jewelry = GetJewelry(bot);
            Assert.That(jewelry, Has.Count.EqualTo(3));
            Assert.That(jewelry.Where(item => item.ItemOptions.Any(link => link.ItemOption?.PowerUpDefinition?.TargetAttribute?.Id == attribute.Id)), Is.Not.Empty, attribute.Designation);

            await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);
            Assert.That(GetJewelry(bot), Is.EqualTo(jewelry), "It's content now.");
        }
    }

    private static async ValueTask<QuestScenario> CreateScenarioAsync()
    {
        var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration { ExcellentJewelry = true };
        return scenario;
    }

    private static List<Item> GetArmor(Player bot)
        => bot.Inventory!.Items.Where(item => item.ItemSlot is >= 2 and <= 6).ToList();

    private static List<Item> GetJewelry(Player bot)
        => bot.Inventory!.Items.Where(item => item.ItemSlot >= InventoryConstants.PendantSlot && item.ItemSlot <= InventoryConstants.Ring2Slot).OrderBy(item => item.ItemSlot).ToList();

    private static byte? GetGroup(Player bot, byte slot) => bot.Inventory!.GetItem(slot)?.Definition?.Group;

    private async ValueTask<List<BotPlayer>> CreateCompanionsAsync(QuestScenario scenario)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, await generator.EnsureCompanionsAsync(300).ConfigureAwait(false)).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            this._names.Add(bot.Name);
            bot.Money = 500_000_000;
        }

        return bots;
    }
}
