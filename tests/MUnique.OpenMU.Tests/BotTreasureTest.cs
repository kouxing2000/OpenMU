// <copyright file="BotTreasureTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests what bots do with the excellent weapons and armors which they find, with the items of season 6.
/// </summary>
[TestFixture]
internal class BotTreasureTest
{
    /// <summary>
    /// Tests that bots want a good part of the excellent items which they find: their gear comes from the merchants and
    /// is upgraded, while an excellent item drops without any upgrade. The bots which aren't in the team of a player put it
    /// on without upgrading it first.
    /// </summary>
    /// <param name="isTeamMember">Whether the bots belong to the team of a player.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ManyExcellentDropsAreWantedAsync(bool isTeamMember)
    {
        const int dropLevelRange = 12;
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var configuration = scenario.Configuration;
        var suitable = 0;
        var wanted = 0;
        var wantedWithJewels = 0;
        foreach (var bot in await CreateBotsAsync(scenario, 150).ConfigureAwait(false))
        {
            if (!isTeamMember)
            {
                bot.Account!.LoginName = "bot0001";
            }

            var highestDropLevel = bot.Level + 5 - configuration.ExcellentItemDropLevelDelta;
            var drops = configuration.Items
                .Where(definition => IsGear(definition)
                                     && definition.DropLevel <= highestDropLevel
                                     && definition.DropLevel > highestDropLevel - dropLevelRange)
                .Select(CreateExcellentItem)
                .Where(item => BotEquipmentHandler.CanWear(bot, item))
                .ToList();
            suitable += drops.Count;
            wanted += drops.Count(item => BotEquipmentHandler.IsUpgradeFor(bot, item));
            await AddBlessAsync(bot, 6).ConfigureAwait(false);
            wantedWithJewels += drops.Count(item => BotEquipmentHandler.IsUpgradeFor(bot, item));
        }

        TestContext.Out.WriteLine($"{wanted} of {suitable} are wanted, {wantedWithJewels} with jewels to upgrade them");
        Assert.That(suitable, Is.GreaterThan(100));
        Assert.That(wanted, Is.GreaterThan(isTeamMember ? suitable / 3 : suitable * 2 / 3));
        Assert.That(wantedWithJewels, Is.GreaterThan(suitable / 2));
    }

    /// <summary>
    /// Tests that the team of a player walks to an excellent armor during a fight, puts it on instead of its upgraded
    /// normal one, upgrades it with its jewels, and keeps it, even when it goes shopping.
    /// </summary>
    [Test]
    public async ValueTask TeamFetchesAndWearsExcellentArmorAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var bots = await CreateBotsAsync(scenario, 100).ConfigureAwait(false);
        foreach (var candidate in bots)
        {
            await AddBlessAsync(candidate, 6).ConfigureAwait(false);
        }

        // The bots are made at random. This one has the points for the excellent armor, even when it's upgraded.
        var (bot, worn) = bots
            .Select(bot => (Bot: bot, Worn: bot.Inventory!.GetItem(InventoryConstants.ArmorSlot)))
            .First(entry => entry.Worn is { Level: >= 3 } armor
                            && armor.Definition!.PossibleItemOptions.Any(IsExcellentOption)
                            && BotEquipmentHandler.IsUpgradeFor(entry.Bot, CreateExcellentItem(armor.Definition))
                            && BotJewelHandler.GetReachableLevels(entry.Bot, CreateExcellentItem(armor.Definition), armor.Level) > 0);
        bot.IsTeamMember = true;
        var map = bot.CurrentMap!;
        var position = Enumerable.Range(30, 200)
            .SelectMany(x => Enumerable.Range(30, 200).Select(y => new Point((byte)x, (byte)y)))
            .First(point => Enumerable.Range(-1, 10).All(dx => Enumerable.Range(-1, 3).All(dy => map.Terrain.WalkMap[point.X + dx, point.Y + dy])));
        await bot.MoveAsync(position).ConfigureAwait(false);
        var settings = new BotMuHelperSettings();
        var handler = new ItemPickupHandler(bot, settings, new MovementHandler(bot, settings));
        var dropPosition = new Point((byte)(position.X + BotMuHelperSettings.TeamHuntingRange), position.Y);

        var normalItem = new TemporaryItem { Definition = worn!.Definition, Durability = 10 };
        await map.AddAsync(new DroppedItem(normalItem, dropPosition, map, null, [bot])).ConfigureAwait(false);
        await handler.PickupItemsAsync(false).ConfigureAwait(false);
        Assert.That(bot.IsWalking, Is.False, "A normal item isn't worth it.");

        var treasure = CreateExcellentItem(worn.Definition!);
        var drop = new DroppedItem(treasure, dropPosition, map, null, [bot]);
        await map.AddAsync(drop).ConfigureAwait(false);
        await handler.PickupItemsAsync(false).ConfigureAwait(false);
        Assert.That(bot.IsWalking, Is.True);

        await bot.MoveAsync(dropPosition).ConfigureAwait(false);
        await handler.PickupItemsAsync(false).ConfigureAwait(false);
        Assert.That(map.GetDrop(drop.Id), Is.Null);
        var reachableLevel = BotJewelHandler.GetReachableLevels(bot, treasure, worn.Level);
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        var newArmor = bot.Inventory!.GetItem(InventoryConstants.ArmorSlot);
        Assert.That(newArmor?.IsExcellent(), Is.True);
        Assert.That(newArmor!.Level, Is.InRange(1, reachableLevel), "A weaker piece may have got some of the jewels.");

        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
        Assert.That(bot.Inventory.GetItem(InventoryConstants.ArmorSlot), Is.SameAs(newArmor), "It doesn't go back to the normal one.");
    }

    /// <summary>
    /// Tests that the player gets the first chance to take a jewel, or an excellent item of its class, no matter whether
    /// a bot belongs to its team. The bots take everything else at once.
    /// </summary>
    [Test]
    public async ValueTask PlayerGetsFirstChanceAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 50).ConfigureAwait(false);
        var bot = (await CreateBotsAsync(scenario, 60).ConfigureAwait(false))[0];
        var player = scenario.Player;
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(player).ConfigureAwait(false);
        await party.AddAsync(bot).ConfigureAwait(false);
        await player.WarpToAsync(new ExitGate { Map = bot.CurrentMap!.Definition, X1 = bot.Position.X, X2 = bot.Position.X, Y1 = bot.Position.Y, Y2 = bot.Position.Y }).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var gear = scenario.Configuration.Items.Where(IsGear).Select(CreateExcellentItem).ToList();
        var suitable = Drop(gear.First(IsForPlayer));
        var unsuitable = Drop(gear.First(item => !IsForPlayer(item)));
        var jewel = Drop(CreateBless());

        foreach (var isTeamMember in new[] { true, false })
        {
            bot.IsTeamMember = isTeamMember;
            Assert.That(ItemPickupHandler.IsLeftToPlayer(bot, suitable, suitable.DroppedAt.AddSeconds(19)), Is.True);
            Assert.That(ItemPickupHandler.IsLeftToPlayer(bot, suitable, suitable.DroppedAt.AddSeconds(20)), Is.False);
            Assert.That(ItemPickupHandler.IsLeftToPlayer(bot, unsuitable, unsuitable.DroppedAt), Is.False);
            Assert.That(ItemPickupHandler.IsLeftToPlayer(bot, jewel, jewel.DroppedAt.AddSeconds(19)), Is.True);
            Assert.That(ItemPickupHandler.IsLeftToPlayer(bot, jewel, jewel.DroppedAt.AddSeconds(20)), Is.False);
        }

        var ownJewel = new DroppedItem(CreateBless(), bot.Position, bot.CurrentMap!, null, [bot]);
        await bot.CurrentMap!.AddAsync(jewel).ConfigureAwait(false);
        await bot.CurrentMap.AddAsync(ownJewel).ConfigureAwait(false);
        await new ItemPickupHandler(bot, new BotMuHelperSettings()).PickupItemsAsync().ConfigureAwait(false);
        Assert.That(bot.CurrentMap.GetDrop(jewel.Id), Is.SameAs(jewel));
        Assert.That(bot.CurrentMap.GetDrop(ownJewel.Id), Is.Null, "Bots which hunt without a player take their jewels at once.");

        await player.MoveAsync(new Point((byte)(bot.Position.X + 20), bot.Position.Y)).ConfigureAwait(false);
        Assert.That(ItemPickupHandler.IsLeftToPlayer(bot, jewel, jewel.DroppedAt), Is.False, "The player went on.");

        Item CreateBless() => new TemporaryItem { Definition = scenario.Configuration.Items.First(item => item is { Group: 14, Number: 13 }), Durability = 1 };
        bool IsForPlayer(Item item) => item.Definition!.QualifiedCharacters.Contains(player.SelectedCharacter!.CharacterClass!);
        DroppedItem Drop(Item item) => new(item, bot.Position, bot.CurrentMap!, null, [player, bot]);
    }

    /// <summary>
    /// Tests that a bot takes an excellent item which is better than its own one except for the upgrades, carries it to
    /// town, and wears it when it's upgraded. It leaves the item, if it can't pay for the jewels.
    /// </summary>
    /// <param name="isTeamMember">Whether the bot belongs to the team of a player.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask TreasureIsUpgradedBeforeWearingItAsync(bool isTeamMember)
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var plugInManager = scenario.GameContext.PlugInManager;
        plugInManager.RegisterPlugIn<IFeaturePlugIn, GuaranteedSuccessFeaturePlugIn>();
        plugInManager.ActivatePlugIn<GuaranteedSuccessFeaturePlugIn>();
        BotOutfitterTest.AddJewelsToMerchant(scenario);
        var (bot, worn) = (await CreateBotsAsync(scenario, 400).ConfigureAwait(false))
            .Select(bot => (Bot: bot, Worn: bot.Inventory!.GetItem(InventoryConstants.ArmorSlot)))
            .First(entry => entry.Worn is { Level: 6 } armor
                            && armor.Definition!.PossibleItemOptions.Any(IsExcellentOption)
                            && BotJewelHandler.GetHighestCopy(entry.Bot, CreateExcellentItem(armor.Definition)).Level >= 7);
        worn!.Level = 15;

        // With enough jewels in its backpack, it could upgrade the treasure right away.
        foreach (var jewel in bot.Inventory!.Items.Where(item => item.Definition is { Group: 14, Number: 13 }).ToList())
        {
            await bot.Inventory.RemoveItemAsync(jewel).ConfigureAwait(false);
        }

        var treasure = bot.PersistenceContext.CreateNew<Item>();
        treasure.AssignValues(CreateExcellentItem(worn.Definition!));
        if (!isTeamMember)
        {
            bot.Account!.LoginName = "bot0001";
        }

        // Nobody gives the other bots the money for the Jewels of Bless.
        bot.Money = 0;
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, treasure), Is.False);
        Assert.That(BotEquipmentHandler.IsWanted(bot, treasure), Is.EqualTo(isTeamMember));
        bot.Money = 1_000_000_000;
        Assert.That(BotEquipmentHandler.IsWanted(bot, treasure), Is.True);
        Assert.That(BotEquipmentHandler.CarriesBetter(bot, treasure), Is.False);

        Assert.That(await bot.Inventory.AddItemAsync(treasure).ConfigureAwait(false), Is.True);
        Assert.That(BotEquipmentHandler.CarriesBetter(bot, CreateExcellentItem(worn.Definition!)), Is.True, "It only needs one.");
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        Assert.That(bot.Inventory.GetItem(InventoryConstants.ArmorSlot), Is.SameAs(worn), "It isn't upgraded yet.");
        Assert.That(BotOutfitter.HasTreasureToUpgrade(bot), Is.True);
        Assert.That(BotShoppingHandler.NeedsShopping(bot, () => 0), Is.True);

        await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
        Assert.That(BotOutfitter.HasTreasureToUpgrade(bot), Is.False);
        Assert.That(bot.Money, Is.InRange(500_000_000, 999_999_999));
        Assert.That(bot.Inventory.GetItem(InventoryConstants.ArmorSlot), Is.SameAs(treasure));
        Assert.That(bot.Inventory.Items, Does.Not.Contain(worn));
        TestContext.Out.WriteLine($"{bot.Level} {worn} -> {treasure}");
    }

    /// <summary>
    /// Tests that a bot spends many jewels only for what it's going to wear for a while: not for an armor which it replaces
    /// a few levels later, and not if they cost more than a half of its money.
    /// </summary>
    [Test]
    public async ValueTask UpgradeHasToBeWorthItsCostsAsync()
    {
        const int cheapLevel = 6;
        const int highLevel = 13;
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        BotOutfitterTest.AddJewelsToMerchant(scenario);
        foreach (var definition in scenario.Configuration.Items.Where(IsGear))
        {
            scenario.AddGoodsToMerchant(new Persistence.BasicModel.Item { Definition = definition, Durability = definition.Durability });
        }

        var bots = await CreateBotsAsync(scenario, 400).ConfigureAwait(false);
        var armors = bots
            .Select(bot => (Bot: bot, Armor: bot.Inventory!.GetItem(InventoryConstants.ArmorSlot)!))
            .Where(entry => entry.Armor is not null)
            .Select(entry => (entry.Bot, Armor: new TemporaryItem { Definition = entry.Armor.Definition }, IsOutgrown: BotUpgradePlanner.IsSoonOutgrown(entry.Bot, new TemporaryItem { Definition = entry.Armor.Definition })))
            .ToList();
        foreach (var (bot, armor, isOutgrown) in armors)
        {
            TestContext.Out.WriteLine($"{bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name}: {armor.Definition!.Name} {(isOutgrown ? "is soon outgrown" : "stays")}");
            foreach (var jewel in bot.Inventory!.Items.Where(item => item.Definition is { Group: 14, Number: 13 or 14 }).ToList())
            {
                await bot.Inventory.RemoveItemAsync(jewel).ConfigureAwait(false);
            }

            bot.Account!.LoginName = "bot0001";
            bot.Money = 1_000_000_000;
            Assert.That(BotUpgradePlanner.IsWorthUpgrading(bot, armor, cheapLevel), Is.True, "A few Jewels of Bless are always fine.");
            Assert.That(BotUpgradePlanner.IsWorthUpgrading(bot, armor, highLevel), Is.EqualTo(!isOutgrown));

            var costs = (cheapLevel * BotOutfitter.GetJewelPrice(bot, ItemConstants.JewelOfBless)!.Value) + ((highLevel - cheapLevel) * BotOutfitter.GetJewelPrice(bot, ItemConstants.JewelOfSoul)!.Value);
            bot.Money = (int)((2 * costs) - 2);
            Assert.That(BotUpgradePlanner.IsWorthUpgrading(bot, armor, highLevel), Is.False, "It saves a half of its money.");
        }

        var low = armors.Where(entry => entry.Bot.Level < 60).ToList();
        var high = armors.Where(entry => entry.Bot.Level > 250).ToList();
        TestContext.Out.WriteLine($"{low.Count(entry => entry.IsOutgrown)} of {low.Count} low ones and {high.Count(entry => entry.IsOutgrown)} of {high.Count} high ones are soon outgrown");
        Assert.That(low.Count(entry => entry.IsOutgrown), Is.GreaterThan(low.Count / 2));
        Assert.That(high.Count(entry => entry.IsOutgrown), Is.LessThan(high.Count / 4));
    }

    /// <summary>
    /// Tests that a bot which isn't in the team of a player puts an excellent armor on as soon as it finds it, although
    /// its normal one is upgraded and it has no jewels, and that it keeps it.
    /// </summary>
    [Test]
    public async ValueTask OtherBotsWearTreasuresAtOnceAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var (bot, worn) = (await CreateBotsAsync(scenario, 150).ConfigureAwait(false))
            .Select(bot => (Bot: bot, Worn: bot.Inventory!.GetItem(InventoryConstants.ArmorSlot)))
            .First(entry => entry.Worn is { } armor
                            && armor.Definition!.PossibleItemOptions.Any(IsExcellentOption)
                            && BotEquipmentHandler.CanWear(entry.Bot, CreateExcellentItem(armor.Definition)));
        bot.Account!.LoginName = "bot0001";
        worn!.Level = 7;
        foreach (var jewel in bot.Inventory!.Items.Where(item => item.Definition is { Group: 14, Number: 13 }).ToList())
        {
            await bot.Inventory.RemoveItemAsync(jewel).ConfigureAwait(false);
        }

        var treasure = bot.PersistenceContext.CreateNew<Item>();
        treasure.AssignValues(CreateExcellentItem(worn.Definition!));
        Assert.That(BotEquipmentHandler.IsWanted(bot, treasure), Is.True);
        Assert.That(await bot.Inventory.AddItemAsync(treasure).ConfigureAwait(false), Is.True);
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        Assert.That(bot.Inventory.GetItem(InventoryConstants.ArmorSlot), Is.SameAs(treasure));

        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        bot.Money = 1_000_000_000;
        await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
        Assert.That(bot.Inventory.GetItem(InventoryConstants.ArmorSlot), Is.SameAs(treasure), "It doesn't go back to the normal one.");
    }

    /// <summary>
    /// Tests that a bot leaves an excellent item to the teammate whom it suits better for a while: to the class to which
    /// the gear belongs, and otherwise to the one with the weaker gear. There is always one who takes it at once.
    /// </summary>
    [Test]
    public async ValueTask BestSuitedTeammateGetsFirstChanceAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 50).ConfigureAwait(false);
        var bots = await CreateBotsAsync(scenario, 400).ConfigureAwait(false);
        var gear = scenario.Configuration.Items.Where(IsGear).Select(CreateExcellentItem).ToList();
        var pairs = bots
            .SelectMany(bot => bots.Select(other => (Bot: bot, Other: other)))
            .Where(pair => IsStartingClass(pair.Bot) && !IsStartingClass(pair.Other))
            .Select(pair => (pair.Bot, pair.Other, Item: gear.FirstOrDefault(item => BotEquipmentHandler.IsUpgradeFor(pair.Bot, item) && BotEquipmentHandler.IsUpgradeFor(pair.Other, item))))
            .Where(entry => entry.Item is not null);
        var (knight, gladiator, item) = pairs.First();
        TestContext.Out.WriteLine($"{item!.Definition!.Name}: {knight.SelectedCharacter!.CharacterClass!.Name} before {gladiator.SelectedCharacter!.CharacterClass!.Name}");
        var drop = new DroppedItem(item, knight.Position, knight.CurrentMap!, null, [knight, gladiator]);
        Assert.That(ItemPickupHandler.IsLeftToTeammate(gladiator, drop, drop.DroppedAt), Is.False, "They aren't in the same party yet.");

        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(knight).ConfigureAwait(false);
        await party.AddAsync(gladiator).ConfigureAwait(false);
        await gladiator.WarpToAsync(new ExitGate { Map = knight.CurrentMap!.Definition, X1 = knight.Position.X, X2 = knight.Position.X, Y1 = knight.Position.Y, Y2 = knight.Position.Y }).ConfigureAwait(false);
        Assert.That(ItemPickupHandler.IsLeftToTeammate(gladiator, drop, drop.DroppedAt.AddSeconds(9)), Is.True);
        Assert.That(ItemPickupHandler.IsLeftToTeammate(gladiator, drop, drop.DroppedAt.AddSeconds(10)), Is.False);
        Assert.That(ItemPickupHandler.IsLeftToTeammate(knight, drop, drop.DroppedAt), Is.False);

        bool IsStartingClass(OfflinePlayer bot) => bot.SelectedCharacter!.CharacterClass!.LevelRequirementByCreation == 0;
    }

    private static bool IsGear(ItemDefinition definition)
        => definition is { DropsFromMonsters: true, Group: < 12, MaximumSockets: 0, IsAmmunition: false }
           && definition.PossibleItemOptions.Any(IsExcellentOption);

    private static bool IsExcellentOption(ItemOptionDefinition definition)
        => definition.PossibleOptions.Any(option => option.OptionType == ItemOptionTypes.Excellent);

    private static Item CreateExcellentItem(ItemDefinition definition)
    {
        var item = new TemporaryItem { Definition = definition, Durability = definition.Durability };
        item.ItemOptions.Add(new ItemOptionLink
        {
            ItemOption = definition.PossibleItemOptions.First(IsExcellentOption).PossibleOptions.First(option => option.OptionType == ItemOptionTypes.Excellent),
        });
        return item;
    }

    private static async ValueTask AddBlessAsync(OfflinePlayer bot, int count)
    {
        var identifier = ItemConstants.JewelOfBless;
        for (var i = 0; i < count; i++)
        {
            var jewel = bot.PersistenceContext.CreateNew<Item>();
            jewel.Definition = bot.GameContext.Configuration.Items.Single(item => item.Group == identifier.Group && item.Number == identifier.Number);
            jewel.Durability = 1;
            Assert.That(await bot.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
        }
    }

    /// <summary>
    /// Creates bots which wear the gear of the merchants.
    /// </summary>
    private static async ValueTask<List<BotPlayer>> CreateBotsAsync(QuestScenario scenario, int maximumLevel)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(maximumLevel).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
        }

        return bots.OrderBy(bot => bot.Level).ToList();
    }
}
