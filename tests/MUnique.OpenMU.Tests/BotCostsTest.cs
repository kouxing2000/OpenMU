// <copyright file="BotCostsTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests that the bots pay for what they use, like the players do.
/// </summary>
[TestFixture]
internal class BotCostsTest
{
    private const short LargeHealingPotion = 3;
    private const short LargeManaPotion = 6;

    /// <summary>
    /// Tests that a bot which runs out of potions pays for the new ones. Only without money, it gets them for free.
    /// </summary>
    /// <param name="money">The money of the bot.</param>
    /// <param name="pays">Whether it should pay.</param>
    [TestCase(1_000_000, true)]
    [TestCase(10, false)]
    public async ValueTask BotPaysForPotionsAsync(int money, bool pays)
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var bot = (await CreateBotsAsync(scenario).ConfigureAwait(false))[0];
        foreach (var potion in bot.Inventory!.Items.Where(item => item.Definition is { Group: 14 }).ToList())
        {
            await bot.DestroyInventoryItemAsync(potion).ConfigureAwait(false);
        }

        bot.Money = money;
        await BotNavigator.EnsurePotionStackAsync(bot, LargeManaPotion).ConfigureAwait(false);

        var charges = bot.Inventory.Items.Where(item => item.Definition is { Group: 14, Number: LargeManaPotion }).Sum(item => (int)item.Durability);
        Assert.That(charges, Is.GreaterThanOrEqualTo(20));
        Assert.That(bot.Money, pays ? Is.LessThan(money) : Is.EqualTo(money));

        var moneyAfterRefill = bot.Money;
        await BotNavigator.EnsurePotionStackAsync(bot, LargeManaPotion).ConfigureAwait(false);
        Assert.That(bot.Money, Is.EqualTo(moneyAfterRefill), "It has enough potions now.");
    }

    /// <summary>
    /// Tests that a bot goes to town when its healing potions run low, but not for mana potions alone. When it is
    /// there anyway, it buys both.
    /// </summary>
    /// <param name="lowPotion">The number of the potion which runs low.</param>
    /// <param name="goesToTown">Whether the bot should go to town.</param>
    [TestCase(LargeHealingPotion, true)]
    [TestCase(LargeManaPotion, false)]
    public async ValueTask BotGoesToTownForHealingPotionsAsync(short lowPotion, bool goesToTown)
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var bot = (await CreateBotsAsync(scenario).ConfigureAwait(false))[0];
        foreach (var item in bot.Inventory!.Items.Where(item => item.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex).ToList())
        {
            await bot.DestroyInventoryItemAsync(item).ConfigureAwait(false);
        }

        bot.Money = 1_000_000;
        foreach (var number in new[] { LargeHealingPotion, LargeManaPotion })
        {
            await BotNavigator.EnsurePotionStackAsync(bot, number).ConfigureAwait(false);
            bot.Inventory.Items.First(item => item.Definition is { Group: 14 } definition && definition.Number == number).Durability = number == lowPotion ? 1 : 100;
        }

        Assert.That(BotShoppingHandler.NeedsShopping(bot, () => 0), Is.EqualTo(goesToTown));
        Assert.That(BotShoppingHandler.NeedsSupplies(bot), Is.True);
    }

    /// <summary>
    /// Tests that an elf needs mana to heal the members of its party.
    /// </summary>
    /// <param name="hasMana">Whether the elf has mana.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask HealingCostsManaAsync(bool hasMana)
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var bots = await CreateBotsAsync(scenario).ConfigureAwait(false);
        var elf = bots.First(bot => bot.SkillList!.Skills.Any(entry => entry.Skill!.SkillType == SkillType.Regeneration));
        var other = bots.First(bot => bot != elf);
        var party = scenario.GameContext.PartyManager.CreateParty();
        await party.AddAsync(elf).ConfigureAwait(false);
        await party.AddAsync(other).ConfigureAwait(false);
        await WarpToHuntingGroundAsync(scenario, elf, other).ConfigureAwait(false);
        foreach (var potion in elf.Inventory!.Items.Where(item => item.Definition is { Group: 14 }).ToList())
        {
            await elf.DestroyInventoryItemAsync(potion).ConfigureAwait(false);
        }

        var mana = elf.Attributes![Stats.CurrentMana] = hasMana ? elf.Attributes[Stats.MaximumMana] : 0;
        var health = other.Attributes![Stats.CurrentHealth] = other.Attributes[Stats.MaximumHealth] * 0.1f;

        await new HealingHandler(elf, new BotMuHelperSettings()).PerformHealthRecoveryAsync().ConfigureAwait(false);

        Assert.That(other.Attributes[Stats.CurrentHealth], hasMana ? Is.GreaterThan(health) : Is.EqualTo(health));
        if (hasMana)
        {
            Assert.That(elf.Attributes[Stats.CurrentMana], Is.LessThan(mana));
        }
    }

    private static async ValueTask<List<BotPlayer>> CreateBotsAsync(QuestScenario scenario)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(100).ConfigureAwait(false);
        var bots = (await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false)).ToList();
        foreach (var bot in bots)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        }

        return bots;
    }

    private static async ValueTask WarpToHuntingGroundAsync(QuestScenario scenario, params Player[] players)
    {
        var map = (await scenario.GameContext.GetMapAsync(0).ConfigureAwait(false))!;
        var (x, y) = Enumerable.Range(30, 200)
            .SelectMany(column => Enumerable.Range(30, 200).Select(row => (X: (byte)column, Y: (byte)row)))
            .First(point => map.Terrain.WalkMap[point.X, point.Y] && !map.Terrain.SafezoneMap[point.X, point.Y]);
        foreach (var player in players)
        {
            await player.WarpToAsync(new ExitGate { Map = map.Definition, X1 = x, X2 = x, Y1 = y, Y2 = y }).ConfigureAwait(false);
        }
    }
}
