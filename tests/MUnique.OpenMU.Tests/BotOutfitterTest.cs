// <copyright file="BotOutfitterTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests for the purchases of the bots, with the merchants of season 6.
/// </summary>
[TestFixture]
internal class BotOutfitterTest
{
    /// <summary>
    /// Tests that companions of all levels buy gear which they can wear, and then don't need anything anymore.
    /// </summary>
    [Test]
    public async ValueTask CompanionsGetFittingGearAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var bots = await CreateCompanionsAsync(scenario, 100).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            var starterGear = GetGear(bot);
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            var gear = GetGear(bot);
            TestContext.Out.WriteLine($"{bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name}: {string.Join(", ", gear.Select(item => $"{item.Definition!.Name} +{item.Level}"))}");

            Assert.That(BotOutfitter.FindNextMerchant(bot), Is.Null, bot.Name);
            Assert.That(gear, Has.Count.GreaterThanOrEqualTo(4));
            Assert.That(gear.Except(starterGear), Has.All.Matches<Item>(bot.CompliesRequirements));
            Assert.That(gear.Except(starterGear), Has.All.Matches<Item>(item => item.Definition!.DropsFromMonsters || item.Definition.IsAmmunition));
            Assert.That(bot.Inventory!.Items.Where(item => item.ItemSlot >= InventoryConstants.EquippableSlotsCount && item.Definition!.Group < 12), Is.Empty);
        }

        Assert.That(bots.SelectMany(GetGear).Count(item => item.Level >= 6), Is.GreaterThan(bots.Count * 2));
    }

    /// <summary>
    /// Tests that an archer who holds arrows and a shield, but no bow, gets one again and puts the shield away.
    /// </summary>
    [Test]
    public async ValueTask ArchersWithoutBowGetOneAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var archers = (await CreateCompanionsAsync(scenario, 400).ConfigureAwait(false)).Where(bot => BotBuild.IsElf(bot.SelectedCharacter!.CharacterClass!)).ToList();
        foreach (var bot in archers)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            foreach (var slot in new[] { InventoryConstants.LeftHandSlot, InventoryConstants.RightHandSlot })
            {
                if (bot.Inventory!.GetItem(slot) is { } held)
                {
                    await bot.DestroyInventoryItemAsync(held).ConfigureAwait(false);
                }
            }

            foreach (var (slot, group, number, level) in new[] { (InventoryConstants.LeftHandSlot, 4, 15, 0), (InventoryConstants.RightHandSlot, 6, 19, 14) })
            {
                var item = bot.PersistenceContext.CreateNew<Item>();
                item.Definition = scenario.Configuration.Items.Single(definition => definition.Group == group && definition.Number == number);
                item.Level = (byte)level;
                item.Durability = item.Definition.Durability;
                await bot.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false);
            }

            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);

            var weapon = BotEquipmentHandler.GetWeapon(bot.Inventory!);
            TestContext.Out.WriteLine($"{bot.Level} {bot.Name}: {weapon?.Definition?.Name} +{weapon?.Level}, points {bot.SelectedCharacter!.LevelUpPoints}, strength {bot.Attributes![Stats.BaseStrength]}, agility {bot.Attributes[Stats.BaseAgility]}");
            if (bot.Level < 50)
            {
                // The merchants of the original game have little for beginners.
                continue;
            }

            Assert.That(weapon?.Definition?.Group, Is.EqualTo(4), bot.Name);
            Assert.That(bot.Inventory!.EquippedAmmunitionItem, Is.Not.Null, bot.Name);
            Assert.That(bot.Inventory.Items.Any(item => item.Definition!.Group == 6), Is.False, bot.Name);
        }

        Assert.That(archers, Is.Not.Empty);
    }

    /// <summary>
    /// Tests that hardly two companions look the same: most of them wear one of many sets, others combine the parts,
    /// and they fight with different weapons.
    /// </summary>
    [Test]
    public async ValueTask CompanionsLookDifferentAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var outfits = new List<(BotOutfitStyle Style, string ClassName, List<Item> Armor, List<Item> Hands)>();
        foreach (var bot in await CreateCompanionsAsync(scenario, 400).ConfigureAwait(false))
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            var gear = GetGear(bot);
            var armor = gear.Where(item => item.Definition!.Group > 6).ToList();
            var hands = gear.Where(item => item.Definition!.Group < 7 && !item.Definition.IsAmmunition).ToList();
            var style = BotStyle.GetOutfitStyle(bot.Name);
            TestContext.Out.WriteLine($"{style} {bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name}: {string.Join(", ", hands.Concat(armor).Select(item => item.Definition!.Name))}");
            Assert.That(hands.Count(item => item.Definition!.Group < 6), Is.GreaterThan(0), bot.Name);
            if (bot.Level > 40)
            {
                outfits.Add((style, bot.SelectedCharacter.CharacterClass.Name, armor, hands));
            }
        }

        var fullSets = outfits.Where(outfit => outfit.Armor.Count >= 4 && outfit.Armor.Select(item => item.Definition!.Number).Distinct().Count() == 1).ToList();
        TestContext.Out.WriteLine($"{outfits.Count} companions, {fullSets.Count} full sets, {fullSets.Select(outfit => outfit.Armor[0].Definition).Distinct().Count()} different ones, {outfits.Select(outfit => outfit.Hands[0].Definition).Distinct().Count()} weapons");
        Assert.That(outfits.Where(outfit => outfit.Style == BotOutfitStyle.Set).Except(fullSets), Is.Empty);

        // The default merchants only sell the simple sets.
        Assert.That(fullSets.Select(outfit => outfit.Armor[0].Definition).Distinct().Count(), Is.GreaterThan(8));
        Assert.That(outfits.Select(outfit => outfit.Hands[0].Definition).Distinct().Count(), Is.GreaterThan(outfits.Count / 6));
    }

    /// <summary>
    /// Tests that a bot which isn't in the team of a player only buys what it can pay for.
    /// </summary>
    [Test]
    public async ValueTask OtherBotsPayAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var bots = await CreateCompanionsAsync(scenario, 60).ConfigureAwait(false);
        var buyers = 0;
        foreach (var bot in bots)
        {
            bot.Account!.LoginName = "bot0001";
            bot.Money = 50_000;
            Assert.That(await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false), Is.Zero);
            Assert.That(bot.Money, Is.EqualTo(50_000));

            bot.Money = 500_000_000;
            var bought = await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            Assert.That(bot.Money, bought > 0 ? Is.LessThan(500_000_000) : Is.EqualTo(500_000_000));
            buyers += bought > 0 ? 1 : 0;
        }

        // What a bot can wear depends on its random class, level and build.
        Assert.That(buyers, Is.GreaterThan(bots.Count / 3));
    }

    /// <summary>
    /// Tests that companions buy a pet which fits their role - fighters an Imp and supporters a Guardian Angel, as soon as
    /// they can wear it, and nobody one of the stronger pets -, that they replace it when it's used up, and that they never
    /// buy or give up a mount.
    /// </summary>
    [Test]
    public async ValueTask CompanionsBuyPetsAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        AddPetsToMerchant(scenario);
        var bots = await CreateCompanionsAsync(scenario, 100).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            if (!IsOldEnough(bot))
            {
                Assert.That(GetPet(bot), Is.Null, bot.Name);
                continue;
            }

            Assert.That(GetPet(bot), Is.Not.Null, bot.Name);
            Assert.That(bot.CompliesRequirements(GetPet(bot)!), Is.True, bot.Name);
            Assert.That(BotOutfitter.FindNextMerchant(bot), Is.Null, bot.Name);
        }

        var supporters = bots.Where(bot => BotBuild.IsSupportElf(bot) && IsOldEnough(bot)).ToList();
        Assert.That(supporters, Is.Not.Empty);
        Assert.That(supporters.Select(GetPetNumber).Distinct(), Is.EqualTo(new short[] { 0 }));
        var fighters = bots.Where(bot => !BotBuild.IsSupportElf(bot) && IsOldEnough(bot)).ToList();
        Assert.That(fighters.Select(GetPetNumber).Distinct(), Is.EqualTo(new short[] { 1 }));

        var fighter = fighters[0];
        var pet = GetPet(fighter)!;
        pet.Durability = pet.Definition!.Durability / 2.0;
        await BotOutfitter.SupplyAsync(fighter).ConfigureAwait(false);
        Assert.That(GetPet(fighter), Is.SameAs(pet), "It's still good.");

        pet.Durability = 1;
        fighter.Money = 5_000_000;
        await BotOutfitter.SupplyAsync(fighter).ConfigureAwait(false);
        Assert.That(GetPet(fighter)!.Durability, Is.EqualTo(pet.Definition.Durability));
        Assert.That(fighter.Money, Is.LessThan(5_000_000), "It pays for it.");
        Assert.That(fighter.Inventory!.Items, Has.No.Member(pet));

        await fighter.DestroyInventoryItemAsync(GetPet(fighter)!).ConfigureAwait(false);
        Assert.That(BotOutfitter.FindNextMerchant(fighter), Is.Not.Null);
        await BotOutfitter.SupplyAsync(fighter).ConfigureAwait(false);
        Assert.That(GetPet(fighter)?.Definition, Is.EqualTo(pet.Definition), "It likes the same one.");

        await fighter.DestroyInventoryItemAsync(GetPet(fighter)!).ConfigureAwait(false);
        var mount = fighter.PersistenceContext.CreateNew<Item>();
        mount.Definition = scenario.Configuration.Items.Single(item => item is { Group: 13, Number: 2 });
        mount.Durability = 1;
        Assert.That(await fighter.Inventory.AddItemAsync(InventoryConstants.PetSlot, mount).ConfigureAwait(false), Is.True);
        await BotOutfitter.SupplyAsync(fighter).ConfigureAwait(false);
        Assert.That(GetPet(fighter), Is.SameAs(mount));

        // The Guardian Angel needs level 23, and the Imp level 28.
        static bool IsOldEnough(OfflinePlayer bot) => bot.Level >= (BotBuild.IsSupportElf(bot) ? 23 : 28);

        static Item? GetPet(Player bot) => bot.Inventory!.GetItem(InventoryConstants.PetSlot);

        static short GetPetNumber(Player bot) => GetPet(bot)!.Definition!.Number;
    }

    /// <summary>
    /// Tests that a bot which nobody supports doesn't buy a pet.
    /// </summary>
    [Test]
    public async ValueTask OtherBotsBuyNoPetsAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        AddPetsToMerchant(scenario);
        var bots = await CreateCompanionsAsync(scenario, 60).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            bot.Account!.LoginName = "bot0001";
            bot.Money = 500_000_000;
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            Assert.That(bot.Inventory!.GetItem(InventoryConstants.PetSlot), Is.Null, bot.Name);
        }
    }

    /// <summary>
    /// Tests that companions upgrade their gear as far as it's worth it for their level, and as they can still wear it, that
    /// they save at least a half of their money, and that they only do it when jewels can't fail.
    /// </summary>
    [Test]
    public async ValueTask CompanionsPerfectTheirGearAsync()
    {
        const int money = 1_000_000_000;
        const int highestLevel = 15;
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        AddJewelsToMerchant(scenario);
        var plugInManager = scenario.GameContext.PlugInManager;
        var soul = plugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(ItemConstants.JewelOfSoul);
        ((SoulJewelConsumeHandlerPlugIn)soul!).Configuration = new UpgradeItemLevelConfiguration { MaximumLevel = highestLevel - 1, SuccessRatePercentage = 50 };
        var bots = await CreateCompanionsAsync(scenario, 400).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            bot.Money = money;
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            Assert.That(BotOutfitter.CanPerfectGear(bot), Is.False, "It could lose its gear.");
        }

        plugInManager.RegisterPlugIn<IFeaturePlugIn, GuaranteedSuccessFeaturePlugIn>();
        plugInManager.ActivatePlugIn<GuaranteedSuccessFeaturePlugIn>();
        var poorBot = bots.First(BotOutfitter.CanPerfectGear);
        poorBot.Money = 2_000_000;
        Assert.That(BotOutfitter.CanPerfectGear(poorBot), Is.False, "It only spends what it earned.");

        foreach (var bot in bots)
        {
            var before = GetGear(bot);
            var goal = BotJewelHandler.GetGoal(bot.Level);
            for (var visit = 0; visit < 10 && (visit == 0 || BotOutfitter.CanPerfectGear(bot)); visit++)
            {
                bot.Money = money;
                await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
                Assert.That(bot.Money, Is.GreaterThanOrEqualTo(money / 2));
            }

            var gear = GetGear(bot);
            TestContext.Out.WriteLine($"{bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name}: {string.Join(", ", gear.Select(item => $"{item.Definition!.Name} +{item.Level} option {GetOptionLevel(item)}"))}");
            Assert.That(gear, Is.EquivalentTo(before), "It wears everything again.");
            Assert.That(gear, Has.All.Matches<Item>(item => item.Level <= goal.ItemLevel && GetOptionLevel(item) <= goal.OptionLevel));
            Assert.That(BotOutfitter.CanPerfectGear(bot), Is.False);

            await AddFoundJewelsAsync(bot).ConfigureAwait(false);
            await BotJewelHandler.TryUpgradeGearAsync(bot).ConfigureAwait(false);
            Assert.That(gear, Has.All.Matches<Item>(item => item.Level <= goal.ItemLevel && GetOptionLevel(item) <= goal.OptionLevel), "It doesn't go further with the jewels which it finds.");
        }

        var finished = bots.SelectMany(bot => GetGear(bot).Where(item => item.Level >= 6).Select(item => item.Level == BotJewelHandler.GetGoal(bot.Level).ItemLevel)).ToList();
        TestContext.Out.WriteLine($"{finished.Count(isFinished => isFinished)} of {finished.Count} pieces reached the goal");
        Assert.That(finished.Count(isFinished => isFinished), Is.GreaterThan(finished.Count / 2));

        int GetOptionLevel(Item item) => item.ItemOptions.FirstOrDefault(link => link.ItemOption?.OptionType == ItemOptionTypes.Option)?.Level ?? 0;

        async ValueTask AddFoundJewelsAsync(Player bot)
        {
            foreach (var kind in new[] { ItemConstants.JewelOfSoul, ItemConstants.JewelOfSoul, ItemConstants.JewelOfLife, ItemConstants.JewelOfLife })
            {
                var jewel = bot.PersistenceContext.CreateNew<Item>();
                jewel.Definition = bot.GameContext.Configuration.Items.First(definition => definition.Group == kind.Group && definition.Number == kind.Number);
                jewel.Durability = 1;
                await bot.Inventory!.AddItemAsync(jewel).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tests that a companion upgrades its wings only as far as its level allows, when each upgrade raises the required
    /// level, that it goes on after it leveled up, and that it keeps on wearing better wings which it already has.
    /// </summary>
    [Test]
    public async ValueTask WingsAreUpgradedAsFarAsTheLevelAllowsAsync()
    {
        const byte tooHighLevel = 7;
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        AddJewelsToMerchant(scenario);
        scenario.GameContext.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GuaranteedSuccessFeaturePlugIn>();
        scenario.GameContext.PlugInManager.ActivatePlugIn<GuaranteedSuccessFeaturePlugIn>();
        var profiles = scenario.Configuration.ItemStatProfiles.Where(profile => profile.Name is "firstTierWing" or "secondTierCape").ToList();
        Assert.That(profiles, Has.Count.EqualTo(2));
        var growth = profiles.Select(profile => profile.LevelPerItemLevel).ToList();
        profiles.ForEach(profile => profile.LevelPerItemLevel = 4);
        try
        {
            var bot = (await CreateCompanionsAsync(scenario, 200).ConfigureAwait(false)).Last();
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            if (bot.Inventory!.GetItem(InventoryConstants.WingsSlot) is { } outgrown)
            {
                await bot.DestroyInventoryItemAsync(outgrown).ConfigureAwait(false);
            }

            bot.Attributes![Stats.Level] = 190;
            await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false);
            var wings = bot.Inventory.GetItem(InventoryConstants.WingsSlot)!;
            Assert.That(wings.Level, Is.Zero);

            await VisitTownAsync().ConfigureAwait(false);
            Assert.That(wings.Level, Is.EqualTo(2), "The next one needs level 192.");
            Assert.That(BotJewelHandler.CountInStock(bot, ItemConstants.JewelOfBless), Is.Zero, "It buys no jewels which it can't use.");

            wings.Level = tooHighLevel;
            await VisitTownAsync().ConfigureAwait(false);
            await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
            Assert.That(bot.CompliesRequirements(wings), Is.False);
            Assert.That(wings.Level, Is.EqualTo(tooHighLevel));

            bot.Attributes[Stats.Level] = 212;
            await VisitTownAsync().ConfigureAwait(false);
            Assert.That(wings.Level, Is.EqualTo(8));

            async ValueTask VisitTownAsync()
            {
                for (var visit = 0; visit < 3; visit++)
                {
                    bot.Money = 1_000_000_000;
                    await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
                    Assert.That(bot.Inventory.GetItem(InventoryConstants.WingsSlot), Is.SameAs(wings));
                }
            }
        }
        finally
        {
            for (var i = 0; i < profiles.Count; i++)
            {
                profiles[i].LevelPerItemLevel = growth[i];
            }
        }
    }

    /// <summary>
    /// Tests that a bot doesn't take off a piece which it couldn't put on again, unless it can wear the new one for sure.
    /// </summary>
    /// <param name="requiredStrength">The strength which the new armor requires in addition to that of the bot.</param>
    /// <param name="isChanged">Whether the bot changes its armor.</param>
    [TestCase(0, true)]
    [TestCase(30, false)]
    public async ValueTask PieceWhichDoesNotFitAnymoreIsNotLostAsync(int requiredStrength, bool isChanged)
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var bot = (await CreateCompanionsAsync(scenario, 60).ConfigureAwait(false)).Last();
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        var inventory = bot.Inventory!;
        foreach (var item in inventory.Items.Where(item => item.ItemSlot >= InventoryConstants.EquippableSlotsCount || item.ItemSlot == InventoryConstants.ArmorSlot).ToList())
        {
            await bot.DestroyInventoryItemAsync(item).ConfigureAwait(false);
        }

        // The strength which the worn armor gives is gone as soon as it's taken off.
        var worn = CreateArmor(Stats.Level, 1000);
        worn.Definition!.BasePowerUpAttributes.Add(new Persistence.BasicModel.ItemBasePowerUpDefinition { TargetAttribute = Stats.TotalStrength, BaseValue = 50 });
        Assert.That(await inventory.AddItemAsync(InventoryConstants.ArmorSlot, worn).ConfigureAwait(false), Is.True);
        var other = CreateArmor(Stats.TotalStrength, (int)bot.Attributes![Stats.BaseStrength] + requiredStrength);
        Assert.That(await inventory.AddItemAsync(other).ConfigureAwait(false), Is.True);
        Assert.That(BotEquipmentHandler.CanWear(bot, other), Is.True);

        var replaced = await BotEquipmentHandler.TryEquipAsync(bot, other, InventoryConstants.ArmorSlot).ConfigureAwait(false);

        Assert.That(replaced, isChanged ? Is.EqualTo(new[] { worn }) : Is.Null);
        Assert.That(inventory.GetItem(InventoryConstants.ArmorSlot), Is.SameAs(isChanged ? other : worn));

        Item CreateArmor(AttributeDefinition attribute, int minimumValue)
        {
            var definition = new Persistence.BasicModel.ItemDefinition
            {
                Name = "Armor",
                Group = 8,
                Number = 500,
                Width = 2,
                Height = 2,
                Durability = 50,
                MaximumItemLevel = 15,
                ItemSlot = scenario.Configuration.Items.First(item => item.Group == 8).ItemSlot,
            };
            definition.QualifiedCharacters.Add(bot.SelectedCharacter!.CharacterClass!);
            definition.Requirements.Add(new Persistence.BasicModel.AttributeRequirement { Attribute = attribute, MinimumValue = minimumValue });
            return new Persistence.BasicModel.Item { Definition = definition, Durability = 50 };
        }
    }

    /// <summary>
    /// Tests that a bot which joins the regular team of a player gets everything at once which it could buy and upgrade
    /// for its level, that it keeps its money, and that it pays for its upgrades from then on.
    /// </summary>
    [Test]
    public async ValueTask NewRegularsAreReadyForTheirLevelAsync()
    {
        const int money = 500_000;
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        AddJewelsToMerchant(scenario);
        var plugInManager = scenario.GameContext.PlugInManager;
        var soul = plugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(ItemConstants.JewelOfSoul);
        ((SoulJewelConsumeHandlerPlugIn)soul!).Configuration = new UpgradeItemLevelConfiguration { MaximumLevel = 14, SuccessRatePercentage = 50 };
        plugInManager.RegisterPlugIn<IFeaturePlugIn, GuaranteedSuccessFeaturePlugIn>();
        plugInManager.ActivatePlugIn<GuaranteedSuccessFeaturePlugIn>();
        var upgraded = 0;
        foreach (var bot in await CreateCompanionsAsync(scenario, 400).ConfigureAwait(false))
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            bot.Account!.LoginName = "bot0001";
            bot.Money = money;
            bot.IsNewRegular = true;
            var time = System.Diagnostics.Stopwatch.StartNew();
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            time.Stop();

            var gear = GetGear(bot).OrderBy(item => item.ItemSlot).ToList();
            TestContext.Out.WriteLine($"{bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name} {bot.Name}, {time.ElapsedMilliseconds} ms: {string.Join(", ", gear.Select(item => $"{item.Definition!.Name} +{item.Level}"))}");
            Assert.That(bot.IsNewRegular, Is.False);
            Assert.That(bot.Money, Is.GreaterThanOrEqualTo(money));
            Assert.That(BotEquipmentHandler.GetWeapon(bot.Inventory!), Is.Not.Null);
            Assert.That(gear.Count(item => item.Definition!.Group > 6), Is.EqualTo(BotGearPlanner.GetPartsPerSet(scenario.Configuration.Items.Where(item => item.DropsFromMonsters && item.QualifiedCharacters.Contains(bot.SelectedCharacter.CharacterClass)))));
            Assert.That(BotJewelHandler.GetPerfectibleGear(bot).Where(entry => BotOutfitter.GetJewelPrice(bot, entry.Jewel) is not null), Is.Empty, "There is nothing left to do.");
            upgraded += gear.Count(item => item.Level > 6);

            var levels = gear.Select(item => item.Level).ToList();
            bot.Money = money;
            bot.IsTeamMember = true;
            bot.SelectedCharacter.Attributes.First(stat => stat.Definition == Stats.Level).Value = 400;
            await BotJewelHandler.PerfectGearAsync(bot, _ => ValueTask.FromResult<Item?>(null)).ConfigureAwait(false);
            Assert.That(gear.Select(item => item.Level), Is.EqualTo(levels), "It doesn't have any jewels left.");
        }

        Assert.That(upgraded, Is.GreaterThan(0));
    }

    /// <summary>
    /// Tests that the gear of a low level isn't upgraded as far as the one which a character keeps.
    /// </summary>
    /// <param name="level">The level of the bot.</param>
    /// <param name="itemLevel">The expected item level.</param>
    /// <param name="optionLevel">The expected level of the option.</param>
    [TestCase(1, 7, 3)]
    [TestCase(199, 7, 3)]
    [TestCase(200, 9, 4)]
    [TestCase(399, 9, 4)]
    [TestCase(400, 15, 7)]
    public void UpgradesDependOnLevel(int level, int itemLevel, int optionLevel)
        => Assert.That(BotJewelHandler.GetGoal(level), Is.EqualTo(((byte)itemLevel, optionLevel)));

    /// <summary>
    /// Tests that a member of a team walks to a merchant when its leader is in town, gets its gear there, and does
    /// it only once per visit - unless somebody talks it into something else.
    /// </summary>
    [Test]
    public async ValueTask TeamGoesShoppingInTownAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 50).ConfigureAwait(false);
        var lorencia = scenario.Configuration.Maps.Single(map => map.Number == 0);
        await scenario.WarpToAsync(lorencia, 135, 125).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario, 60).ConfigureAwait(false);
        var bot = (await BotTeamHandler.FormAsync(scenario.Player, 1).ConfigureAwait(false)).Members.Single();
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        var map = scenario.Player.CurrentMap!;
        await bot.WarpToAsync(new ExitGate { Map = lorencia, X1 = 136, X2 = 136, Y1 = 126, Y2 = 126 }).ConfigureAwait(false);
        var armor = GetGear(bot).Where(item => item.Definition!.Group > 5).ToList();
        armor.ForEach(item => item.Durability = 1);
        var time = new TestTimeProvider();
        await using var navigator = new BotNavigator(bot, time);

        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.PendingBotActions, Is.Empty, "It doesn't stand next to a merchant yet.");
        time.Now += TimeSpan.FromSeconds(5);
        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.IsWalking, Is.True);
        var merchant = BotShoppingHandler.FindMerchantForTeam(bot, map)!.Value;
        await bot.MoveAsync(merchant).ConfigureAwait(false);
        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.PendingBotActions, Has.Count.EqualTo(1));
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);

        Assert.That(GetGear(bot).Where(item => item.Definition!.Group > 5), Is.Not.Empty.And.All.Matches<Item>(item => item.Durability > item.GetMaximumDurabilityOfOnePiece() * 0.75));
        Assert.That(bot.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        armor = GetGear(bot).Where(item => item.Definition!.Group > 5).ToList();
        armor.ForEach(item => item.Durability = 1);
        time.Now += TimeSpan.FromMinutes(5);
        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.PendingBotActions, Is.Empty);

        BotChoices.Set(bot.Name, new BotChoices { Outfit = BotStyle.GetOutfitStyle(bot.Name) == BotOutfitStyle.Mixed ? BotOutfitStyle.Set : BotOutfitStyle.Mixed });
        try
        {
            await FollowAsync().ConfigureAwait(false);
            time.Now += TimeSpan.FromSeconds(5);
            await bot.MoveAsync(BotShoppingHandler.FindMerchantForTeam(bot, map)!.Value).ConfigureAwait(false);
            await FollowAsync().ConfigureAwait(false);
            Assert.That(bot.PendingBotActions, Has.Count.EqualTo(1), "It goes again, because it wants other gear now.");
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            time.Now += TimeSpan.FromMinutes(5);
            await FollowAsync().ConfigureAwait(false);
            Assert.That(bot.PendingBotActions, Is.Empty);
        }
        finally
        {
            BotChoices.Set(bot.Name, null);
        }

        async ValueTask FollowAsync()
            => Assert.That(await navigator.TryFollowTeamLeaderAsync(map, true, false, CancellationToken.None).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// Lets a merchant sell jewels. None of the default configuration does.
    /// </summary>
    /// <param name="scenario">The scenario.</param>
    internal static void AddJewelsToMerchant(QuestScenario scenario)
    {
        foreach (var jewel in new[] { ItemConstants.JewelOfBless, ItemConstants.JewelOfSoul, ItemConstants.JewelOfLife })
        {
            scenario.AddGoodsToMerchant(new Persistence.BasicModel.Item { Definition = scenario.Configuration.Items.Single(item => item.Group == jewel.Group && item.Number == jewel.Number), Durability = 1, ItemSlot = (byte)(200 + jewel.Number!.Value) });
        }
    }

    /// <summary>
    /// Lets a merchant sell all pets which this server has in its shops.
    /// </summary>
    private static void AddPetsToMerchant(QuestScenario scenario)
    {
        foreach (var number in new short[] { 0, 1, 2, 3, 4, 37, 64, 65, 67, 80, 106, 123 })
        {
            var definition = scenario.Configuration.Items.Single(item => item.Group == 13 && item.Number == number);
            scenario.AddGoodsToMerchant(new Persistence.BasicModel.Item { Definition = definition, Durability = definition.Durability, ItemSlot = (byte)(100 + number) });
        }
    }

    private static List<Item> GetGear(Player bot)
        => bot.Inventory!.Items.Where(item => item.ItemSlot < InventoryConstants.EquippableSlotsCount && item.Definition!.Group < 12).ToList();

    private static async ValueTask<List<BotPlayer>> CreateCompanionsAsync(QuestScenario scenario, int maximumLevel)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(maximumLevel).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);
        return bots.OrderBy(bot => bot.Level).ToList();
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
