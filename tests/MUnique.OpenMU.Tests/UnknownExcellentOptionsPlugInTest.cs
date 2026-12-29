// <copyright file="UnknownExcellentOptionsPlugInTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;
using MUnique.OpenMU.GameLogic.PlayerActions.Items;
using MUnique.OpenMU.GameLogic.PlugIns;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests for the <see cref="UnknownExcellentOptionsPlugIn"/>.
/// </summary>
[TestFixture]
public class UnknownExcellentOptionsPlugInTest
{
    private const byte StoreSlot = 5;
    private const int StorePrice = 500;
    private const int PlayerMoney = 1_000_000;

    /// <summary>
    /// Tests that a bought excellent item has one to three different random options instead of the one of the store, and
    /// a ring or a pendant three to six. It keeps everything else and costs what the store item costs.
    /// </summary>
    /// <param name="slot">The slot in which the item is worn.</param>
    /// <param name="expectedCounts">The expected numbers of options.</param>
    /// <returns>The task.</returns>
    [TestCase(3, new[] { 1, 2, 3 })]
    [TestCase(9, new[] { 3, 4, 5, 6 })]
    [TestCase(11, new[] { 3, 4, 5, 6 })]
    public async ValueTask ExcellentItemGetsRandomOptionsAsync(int slot, int[] expectedCounts)
    {
        var definition = CreateDefinition();
        definition.ItemSlot = new BasicModel.ItemSlotType();
        definition.ItemSlot.ItemSlots.Add(slot);
        var excellentOptions = definition.PossibleItemOptions.First().PossibleOptions.ToList();
        var luck = definition.PossibleItemOptions.Last().PossibleOptions.Single();
        var storeItem = CreateStoreItem(definition, excellentOptions[0], luck);
        var foundOptions = new HashSet<IncreasableItemOption>();
        var foundCounts = new HashSet<int>();
        for (var i = 0; i < 200; i++)
        {
            var (player, bought) = await BuyAsync(storeItem).ConfigureAwait(false);

            var options = bought.ItemOptions.Where(link => link.ItemOption!.OptionType == ItemOptionTypes.Excellent).Select(link => link.ItemOption!).ToList();
            Assert.That(options, Is.Unique);
            Assert.That(options, Is.SubsetOf(excellentOptions));
            Assert.That(bought.ItemOptions.Count(link => link.ItemOption == luck), Is.EqualTo(1));
            Assert.That(bought.ItemOptions, Has.Count.EqualTo(options.Count + 1));
            Assert.That(player.Money, Is.EqualTo(PlayerMoney - StorePrice));
            foundOptions.UnionWith(options);
            foundCounts.Add(options.Count);
        }

        Assert.That(foundOptions, Is.EquivalentTo(excellentOptions));
        Assert.That(foundCounts, Is.EquivalentTo(expectedCounts));
        Assert.That(storeItem.ItemOptions.Select(link => link.ItemOption), Is.EqualTo(new[] { excellentOptions[0], luck }));
    }

    /// <summary>
    /// Tests that a normal item is sold as the merchant shows it.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask NormalItemStaysAsItIsAsync()
    {
        var definition = CreateDefinition();
        var luck = definition.PossibleItemOptions.Last().PossibleOptions.Single();

        var (_, bought) = await BuyAsync(CreateStoreItem(definition, luck)).ConfigureAwait(false);

        Assert.That(bought.ItemOptions.Single().ItemOption, Is.SameAs(luck));
    }

    /// <summary>
    /// Tests that the item of another plug-in isn't replaced.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask ItemOfAnotherPlugInIsKeptAsync()
    {
        var definition = CreateDefinition();
        var replacement = CreateItem(definition);
        var purchase = new NpcItemPurchaseArgs(CreateStoreItem(definition, definition.PossibleItemOptions.First().PossibleOptions.First())) { ReplacementItem = replacement };
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        await new UnknownExcellentOptionsPlugIn().BeforePurchaseAsync(player, CreateMerchant(purchase.StoreItem), purchase).ConfigureAwait(false);

        Assert.That(purchase.ReplacementItem, Is.SameAs(replacement));
    }

    /// <summary>
    /// Tests that half of the items get one option, 35 % two and 15 % three.
    /// </summary>
    /// <param name="minimum">The minimum number of options.</param>
    /// <param name="maximum">The maximum number of options.</param>
    /// <param name="roll">The roll of the randomizer.</param>
    /// <param name="expectedCount">The expected number of options.</param>
    [TestCase(1, 3, 0, 1)]
    [TestCase(1, 3, 49, 1)]
    [TestCase(1, 3, 50, 2)]
    [TestCase(1, 3, 84, 2)]
    [TestCase(1, 3, 85, 3)]
    [TestCase(1, 3, 99, 3)]
    [TestCase(2, 3, 34, 2)]
    [TestCase(2, 3, 35, 3)]
    [TestCase(2, 2, 0, 2)]
    [TestCase(2, 1, 0, 2)]
    public void MoreOptionsAreLessProbable(int minimum, int maximum, int roll, int expectedCount)
    {
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(0, It.Is<int>(max => max > roll))).Returns(roll);

        Assert.That(RandomExcellentOptions.SelectCount(minimum, maximum, randomizer.Object), Is.EqualTo(expectedCount));
    }

    /// <summary>
    /// Tests that 40 % of the rings and pendants get three options, 30 % four, 20 % five and 10 % six.
    /// </summary>
    /// <param name="roll">The roll of the randomizer.</param>
    /// <param name="expectedCount">The expected number of options.</param>
    [TestCase(0, 3)]
    [TestCase(39, 3)]
    [TestCase(40, 4)]
    [TestCase(69, 4)]
    [TestCase(70, 5)]
    [TestCase(89, 5)]
    [TestCase(90, 6)]
    [TestCase(99, 6)]
    public void JewelryHasMoreOptions(int roll, int expectedCount)
    {
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(0, It.Is<int>(max => max > roll))).Returns(roll);

        Assert.That(RandomExcellentOptions.SelectCountOfJewelry(randomizer.Object), Is.EqualTo(expectedCount));
    }

    private static async ValueTask<(Player Player, Item BoughtItem)> BuyAsync(Item storeItem)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = PlayerMoney;
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<INpcItemPurchasePlugIn>(new UnknownExcellentOptionsPlugIn());
        player.OpenedNpc = CreateMerchant(storeItem);

        await new BuyNpcItemAction().BuyItemAsync(player, StoreSlot).ConfigureAwait(false);

        return (player, player.Inventory!.Items.Single());
    }

    private static NonPlayerCharacter CreateMerchant(Item storeItem)
    {
        var store = new Mock<ItemStorage>();
        store.SetupAllProperties();
        store.Setup(s => s.Items).Returns(new List<Item> { storeItem });
        return new NonPlayerCharacter(null!, new MonsterDefinition { MerchantStore = store.Object }, null!);
    }

    private static ItemDefinition CreateDefinition()
    {
        var excellent = new BasicModel.ItemOptionDefinition { MaximumOptionsPerItem = 2 };
        for (var i = 1; i <= 6; i++)
        {
            excellent.PossibleOptions.Add(new BasicModel.IncreasableItemOption { Id = Guid.NewGuid(), Number = i, OptionType = ItemOptionTypes.Excellent });
        }

        var luck = new BasicModel.ItemOptionDefinition { MaximumOptionsPerItem = 1 };
        luck.PossibleOptions.Add(new BasicModel.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Luck });

        var definition = new BasicModel.ItemDefinition
        {
            Group = 13,
            Number = 8,
            Value = StorePrice,
            PriceDefinition = new BasicModel.ItemPriceDefinition { BasePriceFormula = "value" },
            Width = 1,
            Height = 1,
            Durability = 50,
        };
        definition.PossibleItemOptions.Add(excellent);
        definition.PossibleItemOptions.Add(luck);
        return definition;
    }

    private static Item CreateStoreItem(ItemDefinition definition, params IncreasableItemOption[] options)
    {
        var item = CreateItem(definition);
        item.ItemSlot = StoreSlot;
        foreach (var option in options)
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = option });
        }

        return item;
    }

    private static Item CreateItem(ItemDefinition definition)
    {
        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        item.Object.Definition = definition;
        item.Object.Durability = definition.Durability;
        return item.Object;
    }
}
