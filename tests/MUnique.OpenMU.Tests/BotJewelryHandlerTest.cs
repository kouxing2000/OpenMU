// <copyright file="BotJewelryHandlerTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests for the <see cref="BotJewelryHandler"/>.
/// </summary>
[TestFixture]
internal class BotJewelryHandlerTest
{
    private const short RingOfMagicNumber = 24;

    /// <summary>
    /// Tests that the bots of all levels wear excellent jewelry which they may wear and which fits how they fight,
    /// that they hardly wear the same, and that they keep it.
    /// </summary>
    [Test]
    public async ValueTask EverybodyGetsFittingJewelryAsync()
    {
        await using var scenario = await CreateScenarioAsync(true).ConfigureAwait(false);
        var bots = await CreateCompanionsAsync(scenario, 400).ConfigureAwait(false);
        var looks = new List<string>();
        foreach (var bot in bots)
        {
            await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);
            var jewelry = GetJewelry(bot);
            looks.Add(string.Join(", ", jewelry.Select(item => item.ToString())));
            TestContext.Out.WriteLine($"{bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name}: {looks[^1]}");

            Assert.That(jewelry, Has.All.Matches<Item>(item => item.IsExcellent() && bot.CompliesRequirements(item)));
            Assert.That(jewelry.Select(item => item.ItemOptions.Count(link => link.ItemOption!.OptionType == ItemOptionTypes.Excellent)), Is.All.InRange(1, 2));
            Assert.That(jewelry.Select(item => item.ItemOptions.Count(link => link.ItemOption!.OptionType == ItemOptionTypes.Option && link.Level is >= 1 and <= 4)), Is.All.EqualTo(1));
            if (bot.Level >= 21)
            {
                Assert.That(jewelry.Select(item => item.ItemSlot), Is.EqualTo(new[] { InventoryConstants.PendantSlot, InventoryConstants.Ring1Slot, InventoryConstants.Ring2Slot }), bot.Name);
                Assert.That(jewelry[1].Definition, Is.Not.EqualTo(jewelry[2].Definition));

                var isCaster = !BotBuild.IsElf(bot.SelectedCharacter.CharacterClass) && bot.Attributes![Stats.TotalEnergy] > bot.Attributes[Stats.TotalStrength];
                var damage = jewelry[0].Definition!.PossibleItemOptions.SelectMany(options => options.PossibleOptions).Select(option => option.PowerUpDefinition?.TargetAttribute);
                Assert.That(damage, Has.Member(isCaster ? Stats.WizardryBaseDmg : Stats.PhysicalBaseDmg));
            }

            await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);
            Assert.That(GetJewelry(bot), Is.EqualTo(jewelry));
        }

        var complete = looks.Where(look => look.Count(character => character == ':') == 3).ToList();
        Assert.That(complete.Distinct().Count(), Is.GreaterThan(complete.Count * 0.9));
    }

    /// <summary>
    /// Tests that a beginner gets nothing until its level is high enough.
    /// </summary>
    [Test]
    public async ValueTask BeginnersWaitAsync()
    {
        await using var scenario = await CreateScenarioAsync(true).ConfigureAwait(false);
        var bot = (await CreateCompanionsAsync(scenario, 50).ConfigureAwait(false)).First();
        bot.Attributes![Stats.Level] = 12;
        await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);
        Assert.That(GetJewelry(bot), Is.Empty);

        bot.Attributes[Stats.Level] = 30;
        await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);
        Assert.That(GetJewelry(bot), Has.Count.EqualTo(3));
    }

    /// <summary>
    /// Tests that the excellent jewelry takes the place of normal one, and that the bot doesn't change back, not
    /// even when it finds a normal ring of a higher level.
    /// </summary>
    [Test]
    public async ValueTask NormalJewelryIsReplacedForeverAsync()
    {
        await using var scenario = await CreateScenarioAsync(true).ConfigureAwait(false);
        var bot = (await CreateCompanionsAsync(scenario, 100).ConfigureAwait(false)).Last();
        foreach (var ring in GetJewelry(bot))
        {
            await bot.DestroyInventoryItemAsync(ring).ConfigureAwait(false);
        }

        var normal = CreateRing(bot);
        Assert.That(await bot.Inventory!.AddItemAsync(InventoryConstants.Ring1Slot, normal).ConfigureAwait(false), Is.True);
        await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);
        var jewelry = GetJewelry(bot);
        Assert.That(jewelry, Has.All.Matches<Item>(BotJewelryHandler.IsPrecious).And.Exactly(3).Items);
        Assert.That(bot.Inventory.Items, Has.No.Member(normal));

        var found = CreateRing(bot);
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, found), Is.False);
        Assert.That(await bot.Inventory.AddItemAsync(found).ConfigureAwait(false), Is.True);
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        Assert.That(GetJewelry(bot), Is.EqualTo(jewelry));
    }

    /// <summary>
    /// Tests that the bots get nothing when the option is off.
    /// </summary>
    [Test]
    public async ValueTask OptionIsOffByDefaultAsync()
    {
        Assert.That(new BotConfiguration().ExcellentJewelry, Is.False);
        await using var scenario = await CreateScenarioAsync(false).ConfigureAwait(false);
        var bot = (await CreateCompanionsAsync(scenario, 100).ConfigureAwait(false)).Last();
        var before = GetJewelry(bot);

        await BotJewelryHandler.WearExcellentJewelryAsync(bot).ConfigureAwait(false);

        Assert.That(GetJewelry(bot), Is.EqualTo(before));
    }

    private static async ValueTask<QuestScenario> CreateScenarioAsync(bool isActive)
    {
        var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration { ExcellentJewelry = isActive };
        return scenario;
    }

    private static async ValueTask<List<BotPlayer>> CreateCompanionsAsync(QuestScenario scenario, int maximumLevel)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(maximumLevel).ConfigureAwait(false);
        return (await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false)).OrderBy(bot => bot.Level).ToList();
    }

    private static List<Item> GetJewelry(Player bot)
        => bot.Inventory!.Items.Where(item => item.ItemSlot >= InventoryConstants.PendantSlot && item.ItemSlot <= InventoryConstants.Ring2Slot).OrderBy(item => item.ItemSlot).ToList();

    private static Item CreateRing(Player bot)
    {
        var ring = bot.PersistenceContext.CreateNew<Item>();
        ring.Definition = bot.GameContext.Configuration.Items.Single(item => item.Group == BotJewelryHandler.JewelryGroup && item.Number == RingOfMagicNumber);
        ring.Level = 4;
        ring.Durability = ring.Definition.Durability;
        return ring;
    }
}
