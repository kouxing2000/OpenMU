// <copyright file="BotOutfitter.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Lets a bot buy the weapons, armors, skill items and pets which fit its level, and lets it put them on or learn
/// them at once. The merchants of the server share their goods: the bot gets everything at the one which it
/// visits (see <see cref="BotShoppingHandler"/>), so it doesn't have to travel from town to town.
/// </summary>
/// <remarks>
/// A bot pays with its own money. The members of the team of a player and the companions get what is missing,
/// and their new gear is upgraded already, because they have to keep pace with the player, no matter how much
/// they earned on the way. Of what they earned beyond that, they spend up to a half per visit on jewels for their gear.
/// Who joins the regular team of a player gets all of it once for free, so that it's ready for its level.
/// </remarks>
internal static class BotOutfitter
{
    /// <summary>
    /// Offers which are worse than the best one by not more than this count as equally good for a practical bot
    /// (see <see cref="BotOutfitStyle.Practical"/>). Its taste decides between them. The others have a wider choice.
    /// </summary>
    private const int PracticalTolerance = 12;

    /// <summary>
    /// A safety net; a bot which starts with nothing needs a weapon, a shield, five armor parts and its skills.
    /// </summary>
    private const int MaximumPurchases = 30;

    /// <summary>
    /// A safety net for those who repeat their upgrades. A pure supporter spends points between them, so she needs one for
    /// each of the item levels from +6 to +15, and one more.
    /// </summary>
    private const int MaximumRounds = 10;

    /// <summary>
    /// The money which a bot keeps for repairs, potions and the way back.
    /// </summary>
    private const int MoneyReserve = 100_000;

    /// <summary>
    /// The money which a supported bot has at least when it goes shopping.
    /// </summary>
    private const int SupportedFunds = 2_000_000;

    /// <summary>
    /// The highest item group of the gear: weapons, shields and armor parts. Jewelry is left out, because it
    /// includes rings which transform the bot.
    /// </summary>
    private const byte LastGearGroup = 11;

    /// <summary>
    /// The number of Jewels of Bless which a supported bot uses at most per visit to upgrade what it already wears.
    /// </summary>
    private const int MaximumBlessPerVisit = 12;

    /// <summary>
    /// The item levels to which the new gear of a supported bot is upgraded: the highest one whose requirements
    /// the bot meets.
    /// </summary>
    private static readonly byte[] SupportedItemLevels = [6, 3];

    /// <summary>
    /// Determines whether the bot gets the money which it's missing.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if the bot belongs to the team of a player, or is a companion.</returns>
    public static bool IsSupported(OfflinePlayer bot) => bot.IsTeamMember || bot.IsNewRegular || BotCompanions.IsCompanion(bot);

    /// <summary>
    /// Finds the merchant who sells what the bot would buy next.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The merchant, or <c>null</c> if the bot needs nothing, or can't pay for it.</returns>
    public static MonsterDefinition? FindNextMerchant(OfflinePlayer bot) => PlanNextPurchase(bot, new HashSet<Item>())?.Merchant;

    /// <summary>
    /// Determines whether a supported bot has the jewels, or the money for them, to improve its gear any further, or
    /// carries a treasure which it wants to upgrade before it wears it.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if a visit in town is worth it.</returns>
    public static bool CanPerfectGear(OfflinePlayer bot)
        => (IsSupported(bot) || BotBuild.IsPureSupporter(bot))
           && (GetCarriedTreasures(bot).Any()
               || BotJewelHandler.GetPerfectibleGear(bot)
                   .Select(entry => entry.Jewel)
                   .Distinct()
                   .Any(jewel => BotJewelHandler.CountInStock(bot, jewel) > 0 || FindAffordableJewel(bot, jewel, GetSavings(bot)) is not null));

    /// <summary>
    /// Determines whether the bot carries a treasure which it can only wear after it upgraded it in town.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if a visit in town is worth it.</returns>
    public static bool HasTreasureToUpgrade(OfflinePlayer bot)
        => GetCarriedTreasures(bot).Any(item => !BotEquipmentHandler.IsUpgradeFor(bot, item));

    /// <summary>
    /// Makes sure that a supported bot can pay the merchant for repairs and potions.
    /// </summary>
    /// <param name="bot">The bot.</param>
    public static void ProvideFunds(OfflinePlayer bot)
    {
        if (IsSupported(bot))
        {
            ProvideMoney(bot, SupportedFunds);
        }
    }

    /// <summary>
    /// Buys everything the bot needs and can pay for. It has to run inside the tick of the bot, like everything
    /// which changes its inventory (see <see cref="OfflinePlayer.PendingBotActions"/>). A new member of a regular team (see
    /// <see cref="OfflinePlayer.IsNewRegular"/>) also gets the jewels, and keeps its money.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The number of bought items.</returns>
    public static async ValueTask<int> SupplyAsync(OfflinePlayer bot)
    {
        if (bot.Inventory is null || !bot.IsAlive)
        {
            return 0;
        }

        var isNewRegular = bot.IsNewRegular;
        var money = bot.Money;
        var savings = GetSavings(bot);
        var isPureSupporter = BotBuild.IsPureSupporter(bot);
        if (isPureSupporter)
        {
            await BotSkillProgressionPlugIn.SpendStatPointsAsync(bot).ConfigureAwait(false);
        }

        await WearTreasuresAsync(bot, savings).ConfigureAwait(false);

        var bought = new List<Item>();
        var refused = new HashSet<Item>();
        while (bought.Count < MaximumPurchases && PlanNextPurchase(bot, refused) is { } purchase)
        {
            if (await BuyAsync(bot, purchase).ConfigureAwait(false))
            {
                bought.Add(purchase.Goods);
            }
            else
            {
                refused.Add(purchase.Offer);
            }
        }

        var isImproving = IsSupported(bot) || isPureSupporter;
        for (var round = 0; isImproving && round < MaximumRounds; round++)
        {
            if (isPureSupporter)
            {
                // Her armor, and each upgrade of it, requires a bit more strength and agility. She has no more than she needs.
                await BotSkillProgressionPlugIn.SpendStatPointsAsync(bot).ConfigureAwait(false);
            }

            var uses = IsSupported(bot) ? await BlessGearAsync(bot).ConfigureAwait(false) : 0;
            uses += await BotJewelHandler.PerfectGearAsync(bot, jewel => BuyJewelAsync(bot, jewel, savings)).ConfigureAwait(false);
            isImproving = (isPureSupporter || isNewRegular) && uses > 0;
        }

        if (isNewRegular)
        {
            bot.IsNewRegular = false;
            ProvideMoney(bot, money);
            bot.Logger.LogInformation("Bot '{Name}' ({Class}, level {Level}) joined the regular team of '{Leader}' with {Items}.", bot.Name, bot.SelectedCharacter?.CharacterClass?.Name, bot.Level, bot.RegularLeaderName, string.Join(", ", bot.Inventory.Items.Where(item => item.ItemSlot < InventoryConstants.EquippableSlotsCount).OrderBy(item => item.ItemSlot)));
        }

        if (bought.Count > 0)
        {
            bot.Logger.LogInformation("Bot '{Name}' ({Class}, level {Level}) bought {Items}.", bot.Name, bot.SelectedCharacter?.CharacterClass?.Name, bot.Level, string.Join(", ", bought.Select(item => $"{item.Definition!.Name} +{item.Level}")));
            bot.GameContext.PlugInManager.GetPlugInPoint<IBotShoppedPlugIn>()?.BotShopped(bot, bought);
        }

        return bought.Count;
    }

    /// <summary>
    /// Determines whether the bot has already spent enough points to wear a set of the merchants.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="part">A part of the set.</param>
    /// <returns><c>true</c>, if it can wear all parts.</returns>
    internal static bool CanWearSet(OfflinePlayer bot, ItemDefinition part)
        => GetOffers(bot)
            .Where(entry => entry.Offer.Definition is { Group: > BotGearPlanner.ShieldGroup and <= LastGearGroup } definition
                            && definition.Number == part.Number
                            && definition.QualifiedCharacters.Contains(bot.SelectedCharacter!.CharacterClass!))
            .All(entry => IsWearable(bot, GetGoods(bot, entry.Offer, item => IsWearable(bot, item))));

    /// <summary>
    /// Gets the kind of gear, of which the bot needs one: a weapon, something for the other hand, or an armor part.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <returns>The kind.</returns>
    internal static byte GetKind(ItemDefinition definition)
        => BotGearPlanner.IsForOtherHand(definition)
            ? BotGearPlanner.ShieldGroup
            : (byte)Math.Max(definition.Group, BotGearPlanner.LastWeaponGroup);

    /// <summary>
    /// Gets all the points of the bot: those which it spent already, and those which it still has.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="characterClass">Its class.</param>
    /// <returns>The number of points.</returns>
    internal static long GetTotalPoints(Player player, CharacterClass characterClass)
        => BotProgression.GetTotalPoints(
            player.SelectedCharacter!.LevelUpPoints,
            characterClass,
            stat => (long)(player.Attributes?[stat] ?? 0) - (long)characterClass.StatAttributes.First(attribute => attribute.Attribute == stat).BaseValue);

    /// <summary>
    /// Gets the money which the bot doesn't spend on jewels during a visit, but saves for its next gear: at least a half.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The money.</returns>
    internal static int GetSavings(OfflinePlayer bot) => Math.Max(SupportedFunds, bot.Money - (bot.Money / 2));

    /// <summary>
    /// Gets the price of a jewel.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="jewel">The jewel.</param>
    /// <returns>The price, or <c>null</c> if no merchant sells it.</returns>
    internal static long? GetJewelPrice(OfflinePlayer bot, ItemIdentifier jewel)
        => FindJewel(bot, jewel) is { } offer ? GetPrice(bot, offer) : null;

    /// <summary>
    /// Determines whether any merchant sells the item.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>true</c>, if the bot could buy it.</returns>
    internal static bool IsSold(Player bot, ItemDefinition definition) => GetOffers(bot).Any(entry => entry.Offer.Definition == definition);

    private static IEnumerable<(MonsterDefinition Merchant, Item Offer)> GetOffers(Player bot)
        => bot.GameContext.Configuration.Monsters
            .Where(monster => monster is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore.Items.Count: > 0 })
            .SelectMany(monster => monster.MerchantStore!.Items.Select(item => (Merchant: monster, Offer: item)));

    private static Purchase? PlanNextPurchase(OfflinePlayer bot, IReadOnlySet<Item> refused)
    {
        if (bot.SelectedCharacter?.CharacterClass is not { } characterClass || bot.Inventory is not { } inventory)
        {
            return null;
        }

        var offers = GetOffers(bot)
            .Where(entry => entry.Offer.Definition is { IsActive: true } definition
                            && definition.QualifiedCharacters.Contains(characterClass)
                            && BotGearPlanner.SuitsBuild(characterClass, bot.Name, definition)
                            && !refused.Contains(entry.Offer))
            .ToList();

        // The Orbs of Summoning with a higher level teach to summon a stronger monster. The bot only needs the best one.
        foreach (var (merchant, offer) in offers.OrderByDescending(entry => entry.Offer.Level))
        {
            if (BotSkillHandler.WantsSkillItem(bot, offer)
                && inventory.Items.All(item => item.Definition != offer.Definition)
                && CanPay(bot, offer))
            {
                return new Purchase(merchant, offer, offer);
            }
        }

        return PlanGear(bot, characterClass, offers, refused) ?? PlanPet(bot, offers);
    }

    private static Purchase? PlanGear(OfflinePlayer bot, CharacterClass characterClass, IEnumerable<(MonsterDefinition Merchant, Item Offer)> offers, IReadOnlySet<Item> refused)
    {
        // Rewards of events, like the weapons of the archangel, are strong and require little, so every bot of a
        // class would end up with the same one.
        var gear = offers
            .Where(entry => entry.Offer.Definition is { Group: <= LastGearGroup, DropsFromMonsters: true })
            .ToList();
        var wanted = GetWantedGear(bot, characterClass);
        foreach (var kind in gear.GroupBy(entry => GetKind(entry.Offer.Definition!)).OrderBy(kind => kind.Key))
        {
            if (kind.Key > BotGearPlanner.ShieldGroup
                && BotStyle.GetOutfitStyle(characterClass, bot.Name) == BotOutfitStyle.Set
                && TryPlanSet(bot, gear.Where(entry => entry.Offer.Definition!.Group > BotGearPlanner.ShieldGroup).ToList(), wanted, refused, out var part))
            {
                return part; // This was about all parts.
            }

            Purchase? purchase;
            if (kind.Key == BotGearPlanner.ShieldGroup && TryPlanSecondWeapon(bot, characterClass, gear, out purchase))
            {
                // It doesn't need a shield.
            }
            else if (kind.Key == BotGearPlanner.ShieldGroup && TryPlanShieldForWeapon(bot, kind, out purchase))
            {
                // It decided to fight with a shield from now on.
            }
            else if (!TryPlanWanted(bot, kind, wanted, out purchase))
            {
                purchase = PlanUpgrade(bot, kind);
            }

            if (purchase is not null)
            {
                return purchase;
            }
        }

        return null;
    }

    /// <summary>
    /// Plans to buy the pet which suits a supported bot, when it has none, or an almost used up one.
    /// </summary>
    private static Purchase? PlanPet(OfflinePlayer bot, IEnumerable<(MonsterDefinition Merchant, Item Offer)> offers)
        => IsSupported(bot) && BotPetHandler.NeedsPet(bot)
            ? offers
                .Where(entry => BotPetHandler.IsSuitable(bot, entry.Offer.Definition!)
                                && BotEquipmentHandler.CanWear(bot, entry.Offer)
                                && CanPay(bot, entry.Offer))
                .Select(entry => new Purchase(entry.Merchant, entry.Offer, entry.Offer, InventoryConstants.PetSlot))
                .FirstOrDefault()
            : null;

    /// <summary>
    /// Gets what the bot spends its points for because it likes it. A practical bot takes what is the best.
    /// </summary>
    private static HashSet<ItemDefinition> GetWantedGear(OfflinePlayer bot, CharacterClass characterClass)
    {
        if (BotStyle.GetOutfitStyle(characterClass, bot.Name) == BotOutfitStyle.Practical)
        {
            return [];
        }

        return BotGearPlanner
            .ChooseCandidates(bot.GameContext.Configuration, characterClass, bot.Name, BotSkillProgressionPlugIn.GetGearRequirementLevel(bot), GetTotalPoints(bot, characterClass))
            .Select(candidate => candidate.Definition)
            .ToHashSet();
    }

    /// <summary>
    /// Plans to buy the complete set which the bot likes. It only changes from one complete set to a better one.
    /// </summary>
    /// <returns><c>true</c>, if there is a complete set which the bot can wear, even if it needs nothing.</returns>
    private static bool TryPlanSet(OfflinePlayer bot, IReadOnlyCollection<(MonsterDefinition Merchant, Item Offer)> armor, IReadOnlySet<ItemDefinition> wanted, IReadOnlySet<Item> refused, out Purchase? purchase)
    {
        purchase = null;
        if (refused.Any(offer => offer.Definition!.Group is > BotGearPlanner.ShieldGroup and <= LastGearGroup))
        {
            return true; // There is no room to change. The bot would only try all the other sets.
        }

        var partsPerSet = BotGearPlanner.GetPartsPerSet(armor.Select(entry => entry.Offer.Definition!));
        var sets = armor
            .Select(entry => (entry.Merchant, entry.Offer, Goods: GetGoods(bot, entry.Offer, item => IsWearable(bot, item))))
            .Where(entry => IsWearable(bot, entry.Goods))
            .GroupBy(entry => entry.Offer.Definition!.Number)
            .Select(set => set.DistinctBy(entry => entry.Offer.Definition!.Group).ToList())
            .Where(parts => parts.Count == partsPerSet)
            .Select(parts => (Parts: parts, Score: parts.Average(entry => BotEquipmentHandler.GetScore(entry.Goods))))
            .ToList();
        if (sets.Count == 0)
        {
            return false;
        }

        var isPureSupporter = BotBuild.IsPureSupporter(bot);
        var bestScore = sets.Max(set => set.Score);
        var tolerance = BotGearPlanner.GetSetTolerance(isPureSupporter, bestScore);
        var choice = sets
            .Where(set => set.Score >= bestScore - tolerance)
            .OrderByDescending(set => wanted.Contains(set.Parts[0].Offer.Definition!))
            .ThenBy(set => BotStyle.GetTaste(bot.Name, set.Parts[0].Offer.Definition!))
            .First();
        var favorite = sets.FirstOrDefault(set => IsFavoriteSet(bot, set.Parts[0].Offer.Definition!));
        choice = favorite.Parts is null ? choice : favorite;
        var worn = choice.Parts.Select(entry => bot.Inventory!.GetItem(GetSlot(entry.Offer.Definition!))).ToList();
        var isCompleteSet = worn.All(item => item is not null) && worn.Select(item => item!.Definition!.Number).Distinct().Count() == 1;
        var gain = isPureSupporter
            ? choice.Parts.Average(entry => entry.Offer.Definition!.DropLevel) - worn.Average(item => item?.Definition!.DropLevel ?? 0)
            : choice.Score - worn.Average(item => item is null ? 0 : BotEquipmentHandler.GetScore(item));
        if (favorite.Parts is not null || (isCompleteSet ? gain > 0 : gain >= -tolerance))
        {
            purchase = choice.Parts
                .Where(entry => IsMissing(entry.Goods, bot.Inventory!.GetItem(GetSlot(entry.Offer.Definition!))) && CanPay(bot, entry.Goods))
                .Select(entry => new Purchase(entry.Merchant, entry.Offer, entry.Goods, GetSlot(entry.Offer.Definition!)))
                .FirstOrDefault();
        }

        return true;

        // The bot doesn't throw a treasure away for the look. A pure supporter makes one out of each part of her next set, too.
        bool IsMissing(Item part, Item? wornPart)
            => wornPart?.Definition != part.Definition
               && (wornPart is null || isPureSupporter || !(wornPart.IsExcellent() || wornPart.IsAncient()) || BotEquipmentHandler.IsBetter(part, wornPart));
    }

    /// <summary>
    /// Determines whether the bot decided for the set, and hasn't outgrown it since.
    /// </summary>
    private static bool IsFavoriteSet(OfflinePlayer bot, ItemDefinition part)
        => BotChoices.Get(bot.Name).FavoriteSet == part.Number
           && BotGearPlanner
               .GetChoosableSets(bot.GameContext.Configuration, bot.SelectedCharacter!.CharacterClass!, bot.Name, BotSkillProgressionPlugIn.GetGearRequirementLevel(bot))
               .Any(set => set.Number == part.Number);

    /// <summary>
    /// Plans to buy a second weapon of the same kind, if the bot likes to fight with two of them.
    /// </summary>
    /// <returns><c>true</c>, if the bot fights with two weapons, even if it needs nothing.</returns>
    private static bool TryPlanSecondWeapon(OfflinePlayer bot, CharacterClass characterClass, IEnumerable<(MonsterDefinition Merchant, Item Offer)> gear, out Purchase? purchase)
    {
        purchase = null;
        if (!BotStyle.PrefersTwoWeapons(characterClass, bot.Name)
            || bot.Inventory!.GetItem(InventoryConstants.LeftHandSlot) is not { Definition: { Group: <= BotGearPlanner.LastWeaponGroup, Width: < 2 } definition } weapon
            || definition.ItemSlot?.ItemSlots.Contains(InventoryConstants.RightHandSlot) != true)
        {
            return false;
        }

        var second = bot.Inventory.GetItem(InventoryConstants.RightHandSlot);
        var hasSecond = second?.Definition?.Group <= BotGearPlanner.LastWeaponGroup;
        if (hasSecond && !IsMuchBetter(weapon, second!))
        {
            return true;
        }

        var (merchant, offer) = gear.FirstOrDefault(entry => entry.Offer.Definition == definition);
        if (offer is null)
        {
            return hasSecond;
        }

        var goods = GetGoods(bot, offer, item => IsWearable(bot, item));
        if (IsWearable(bot, goods) && CanPay(bot, goods) && (!hasSecond || IsMuchBetter(goods, second!)))
        {
            purchase = new Purchase(merchant, offer, goods, InventoryConstants.RightHandSlot);
        }

        return true;
    }

    /// <summary>
    /// Plans to buy a shield instead of the second weapon, if the bot changed its mind about how to fight. A shield never
    /// looks better than a weapon, so it wouldn't do that on its own.
    /// </summary>
    /// <returns><c>true</c>, if it gives up the second weapon.</returns>
    private static bool TryPlanShieldForWeapon(OfflinePlayer bot, IEnumerable<(MonsterDefinition Merchant, Item Offer)> shields, out Purchase? purchase)
    {
        purchase = null;
        if (BotChoices.Get(bot.Name).TwoWeapons != false
            || bot.Inventory!.GetItem(InventoryConstants.RightHandSlot)?.Definition is not { Group: <= BotGearPlanner.LastWeaponGroup, IsAmmunition: false })
        {
            return false;
        }

        purchase = shields
            .Where(entry => entry.Offer.Definition!.Group == BotGearPlanner.ShieldGroup)
            .Select(entry => new Purchase(entry.Merchant, entry.Offer, GetGoods(bot, entry.Offer, item => IsWearable(bot, item)), InventoryConstants.RightHandSlot))
            .Where(plan => IsWearable(bot, plan.Goods) && CanPay(bot, plan.Goods))
            .MaxBy(plan => BotEquipmentHandler.GetScore(plan.Goods));
        return purchase is not null;
    }

    /// <summary>
    /// Plans to buy what the bot spends its points for. It keeps what it has, if that's better.
    /// </summary>
    /// <returns><c>true</c>, if the bot can wear what it wants, even if it needs nothing.</returns>
    private static bool TryPlanWanted(OfflinePlayer bot, IEnumerable<(MonsterDefinition Merchant, Item Offer)> kind, IReadOnlySet<ItemDefinition> wanted, out Purchase? purchase)
    {
        purchase = null;
        var (merchant, offer) = kind.FirstOrDefault(entry => wanted.Contains(entry.Offer.Definition!));
        if (offer is null)
        {
            return false;
        }

        var goods = GetGoods(bot, offer, item => IsWearable(bot, item));
        if (!IsWearable(bot, goods))
        {
            return false;
        }

        var slot = GetSlot(offer.Definition!);

        // A bow and a crossbow are held in different hands.
        var worn = offer.Definition!.Group <= BotGearPlanner.LastWeaponGroup && !BotGearPlanner.IsForOtherHand(offer.Definition)
            ? BotEquipmentHandler.GetWeapon(bot.Inventory!)
            : bot.Inventory!.GetItem(slot);

        var isBetter = worn is null
                       || (worn.Definition == offer.Definition
                           ? IsMuchBetter(goods, worn)
                           : BotEquipmentHandler.IsBetter(goods, worn));
        if (isBetter && CanPay(bot, goods))
        {
            purchase = new Purchase(merchant, offer, goods, slot);
        }

        return true;
    }

    /// <summary>
    /// Plans to buy something which is much better than what the bot wears. Its taste decides between the offers
    /// which are about equally good.
    /// </summary>
    private static Purchase? PlanUpgrade(OfflinePlayer bot, IEnumerable<(MonsterDefinition Merchant, Item Offer)> kind)
    {
        var upgrades = kind
            .Select(entry => (entry.Merchant, entry.Offer, Goods: GetGoods(bot, entry.Offer, item => BotEquipmentHandler.IsUpgradeFor(bot, item))))
            .Select(entry => (entry.Merchant, entry.Offer, entry.Goods, Gain: BotEquipmentHandler.GetGain(bot, entry.Goods)))
            .Where(upgrade => upgrade.Gain > 0 && CanPay(bot, upgrade.Goods))
            .ToList();
        if (upgrades.Count == 0)
        {
            return null;
        }

        // The gain has to be higher than the tolerance, so that the bot sticks to its choice.
        var tolerance = BotStyle.GetOutfitStyle(bot.SelectedCharacter?.CharacterClass, bot.Name) == BotOutfitStyle.Practical
            ? PracticalTolerance
            : BotStyle.GetTolerance(upgrades.Max(upgrade => BotEquipmentHandler.GetScore(upgrade.Goods)));
        var requiredGain = Math.Max(tolerance + 1, upgrades.Max(upgrade => upgrade.Gain) - tolerance);
        return upgrades
            .Where(upgrade => upgrade.Gain >= requiredGain)
            .OrderBy(upgrade => BotStyle.GetTaste(bot.Name, upgrade.Offer.Definition!))
            .ThenByDescending(upgrade => upgrade.Gain)
            .Select(upgrade => new Purchase(upgrade.Merchant, upgrade.Offer, upgrade.Goods))
            .FirstOrDefault();
    }

    private static bool IsMuchBetter(Item item, Item worn)
    {
        var score = BotEquipmentHandler.GetScore(item);
        return score - BotEquipmentHandler.GetScore(worn) > BotStyle.GetTolerance(score);
    }

    /// <summary>
    /// The bot shouldn't depend on the bonus of what it takes off.
    /// </summary>
    private static bool IsWearable(OfflinePlayer bot, Item item)
        => BotEquipmentHandler.CanWear(bot, item) && BotGearPlanner.MeetsRequirementsOnBaseStats(bot, item);

    private static byte GetSlot(ItemDefinition definition) => (byte)definition.ItemSlot!.ItemSlots.Min();

    /// <summary>
    /// Gets what the bot gets for the offer: a supported bot gets the item upgraded as far as it's suitable.
    /// </summary>
    private static Item GetGoods(OfflinePlayer bot, Item offer, Predicate<Item> isSuitable)
    {
        if (!IsSupported(bot))
        {
            return offer;
        }

        foreach (var level in SupportedItemLevels.Where(level => level > offer.Level && level <= offer.Definition!.MaximumItemLevel))
        {
            var upgraded = new TemporaryItem();
            upgraded.AssignValues(offer);
            upgraded.Level = level;
            upgraded.Durability = upgraded.GetMaximumDurabilityOfOnePiece();
            if (isSuitable(upgraded))
            {
                return upgraded;
            }
        }

        return offer;
    }

    private static bool CanPay(OfflinePlayer bot, Item goods)
        => IsSupported(bot) || GetPriceCalculator(bot).CalculateFinalBuyingPrice(goods) + MoneyReserve <= bot.Money;

    private static void ProvideMoney(OfflinePlayer bot, int amount)
    {
        if (bot.Money < amount)
        {
            _ = bot.TryAddMoney(amount - bot.Money);
        }
    }

    private static async ValueTask<bool> BuyAsync(OfflinePlayer bot, Purchase purchase)
    {
        if (await AddAsync(bot, purchase.Goods).ConfigureAwait(false) is not { } item)
        {
            return false;
        }

        if (await TryUseAsync(bot, item, purchase.Slot).ConfigureAwait(false))
        {
            return true;
        }

        await bot.DestroyInventoryItemAsync(item).ConfigureAwait(false);
        _ = bot.TryAddMoney(GetPrice(bot, purchase.Goods));
        return false;
    }

    private static ItemPriceCalculator GetPriceCalculator(OfflinePlayer bot) => new(bot.GameContext.Configuration);

    private static int GetPrice(OfflinePlayer bot, Item goods)
        => (int)Math.Min(GetPriceCalculator(bot).CalculateFinalBuyingPrice(goods), bot.GameContext.Configuration.MaximumInventoryMoney);

    /// <summary>
    /// Pays for the goods, and puts them into the backpack.
    /// </summary>
    private static async ValueTask<Item?> AddAsync(OfflinePlayer bot, Item goods)
    {
        var price = GetPrice(bot, goods);
        if (IsSupported(bot))
        {
            ProvideMoney(bot, price);
        }

        if (bot.Inventory!.CheckInvSpace(goods) is not { } slot || !bot.TryRemoveMoney(price))
        {
            return null;
        }

        var item = bot.PersistenceContext.CreateNew<Item>();
        item.AssignValues(goods);
        item.ItemSlot = slot;
        if (await bot.Inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            return item;
        }

        bot.PersistenceContext.Detach(item);
        _ = bot.TryAddMoney(price);
        return null;
    }

    /// <summary>
    /// Buys Jewels of Bless, if there is a merchant who sells them, and upgrades the worn gear with them.
    /// </summary>
    /// <returns>The number of used jewels.</returns>
    private static async ValueTask<int> BlessGearAsync(OfflinePlayer bot)
    {
        var bless = ItemConstants.JewelOfBless;
        if (FindJewel(bot, bless) is not { } offer)
        {
            return 0;
        }

        var needed = bot.Inventory!.Items
            .Where(item => item.ItemSlot < InventoryConstants.EquippableSlotsCount && item.Definition?.IsAmmunition == false)
            .Sum(item => BotJewelHandler.GetReachableLevels(bot, item, SupportedItemLevels[0], SupportedItemLevels[0]));
        needed = Math.Min(needed, MaximumBlessPerVisit);
        var stock = BotJewelHandler.CountInStock(bot, bless);
        while (stock < needed && await AddAsync(bot, offer).ConfigureAwait(false) is not null)
        {
            stock++;
        }

        return needed > 0 ? await BotJewelHandler.TryUpgradeGearAsync(bot, needed).ConfigureAwait(false) : 0;
    }

    /// <summary>
    /// Upgrades the excellent and ancient items which the bot found, and puts them on. When the money doesn't suffice,
    /// it keeps the item until the next visit.
    /// </summary>
    private static async ValueTask WearTreasuresAsync(OfflinePlayer bot, int savings)
    {
        foreach (var item in GetCarriedTreasures(bot).ToList())
        {
            _ = await BotJewelHandler.UpgradeForWearingAsync(bot, item, jewel => BuyJewelAsync(bot, jewel, savings)).ConfigureAwait(false);
            _ = await TryUseAsync(bot, item, null).ConfigureAwait(false);
        }
    }

    private static IEnumerable<Item> GetCarriedTreasures(OfflinePlayer bot)
        => bot.Inventory!.Items.Where(item => item.ItemSlot >= InventoryConstants.EquippableSlotsCount
                                              && BotEquipmentHandler.IsTreasure(item)
                                              && BotEquipmentHandler.IsWanted(bot, item));

    /// <summary>
    /// Buys a jewel with the money which the bot earned itself. A supported bot gets the money for the Jewels of Bless, like for new gear.
    /// A new member of a regular team gets it for all jewels.
    /// </summary>
    private static async ValueTask<Item?> BuyJewelAsync(OfflinePlayer bot, ItemIdentifier jewel, int savings)
        => (bot.IsNewRegular || (jewel == ItemConstants.JewelOfBless && IsSupported(bot)) ? FindJewel(bot, jewel) : FindAffordableJewel(bot, jewel, savings)) is { } offer
            ? await AddAsync(bot, offer).ConfigureAwait(false)
            : null;

    private static Item? FindJewel(OfflinePlayer bot, ItemIdentifier jewel)
        => GetOffers(bot).FirstOrDefault(entry => entry.Offer.Definition is { } definition && new ItemIdentifier(definition.Number, definition.Group) == jewel).Offer;

    /// <summary>
    /// Finds a jewel which the bot can pay without touching its savings.
    /// </summary>
    private static Item? FindAffordableJewel(OfflinePlayer bot, ItemIdentifier jewel, int savings)
        => FindJewel(bot, jewel) is { } offer && (long)GetPrice(bot, offer) + savings <= bot.Money ? offer : null;

    private static async ValueTask<bool> TryUseAsync(OfflinePlayer bot, Item item, byte? slot)
    {
        if (slot is null && item.Definition!.Group > LastGearGroup)
        {
            await BotSkillHandler.TryLearnSkillsAsync(bot).ConfigureAwait(false);
            return !bot.Inventory!.Items.Contains(item);
        }

        var replaced = slot is { } wantedSlot
            ? await BotEquipmentHandler.TryEquipAsync(bot, item, wantedSlot).ConfigureAwait(false)
            : await BotEquipmentHandler.TryEquipAsync(bot, item).ConfigureAwait(false);
        if (replaced is null)
        {
            return false;
        }

        foreach (var oldItem in replaced)
        {
            var sellingPrice = GetPriceCalculator(bot).CalculateSellingPrice(oldItem, oldItem.Durability());
            await bot.DestroyInventoryItemAsync(oldItem).ConfigureAwait(false);
            _ = bot.TryAddMoney((int)Math.Min(sellingPrice, int.MaxValue));
        }

        return true;
    }

    /// <summary>
    /// What the bot buys next.
    /// </summary>
    /// <param name="Merchant">The merchant who sells it.</param>
    /// <param name="Offer">The offer of the merchant.</param>
    /// <param name="Goods">What the bot gets for it.</param>
    /// <param name="Slot">The slot where the bot wants to wear it, even if it isn't better than what it wears there.</param>
    private sealed record Purchase(MonsterDefinition Merchant, Item Offer, Item Goods, byte? Slot = null);
}
