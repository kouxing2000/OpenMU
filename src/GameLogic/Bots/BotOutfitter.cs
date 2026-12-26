// <copyright file="BotOutfitter.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Lets a bot buy the weapons, armors and skill items which fit its level, and lets it put them on or learn
/// them at once. The merchants of the server share their goods: the bot gets everything at the one which it
/// visits (see <see cref="BotShoppingHandler"/>), so it doesn't have to travel from town to town.
/// </summary>
/// <remarks>
/// A bot pays with its own money. The members of the team of a player and the companions get what is missing,
/// and their new gear is upgraded already, because they have to keep pace with the player, no matter how much
/// they earned on the way.
/// </remarks>
internal static class BotOutfitter
{
    /// <summary>
    /// Offers which are worse than the best one by not more than this count as equally good. The taste of the
    /// bot decides between them, so that the bots of the same class and level don't all look the same.
    /// </summary>
    private const int ChoiceTolerance = 12;

    /// <summary>
    /// How much better an offer has to be than the worn gear, so that the bot doesn't change its clothes after
    /// each level. It's more than the <see cref="ChoiceTolerance"/>, so that the bot sticks to its choice.
    /// </summary>
    private const int MinimumGain = ChoiceTolerance + 1;

    /// <summary>
    /// A safety net; a bot which starts with nothing needs a weapon, a shield, five armor parts and its skills.
    /// </summary>
    private const int MaximumPurchases = 30;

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
    /// The highest item group of the weapons, which all compete for the same hands.
    /// </summary>
    private const byte LastWeaponGroup = 5;

    /// <summary>
    /// The number of Jewels of Bless which a supported bot uses at most per visit to upgrade what it already wears.
    /// </summary>
    private const int MaximumBlessPerVisit = 12;

    /// <summary>
    /// The item levels to which the new gear of a supported bot is upgraded: the highest one whose requirements
    /// the bot meets.
    /// </summary>
    private static readonly byte[] SupportedItemLevels = [6, 3];

    private static readonly ItemPriceCalculator PriceCalculator = new();

    /// <summary>
    /// Determines whether the bot gets the money which it's missing.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if the bot belongs to the team of a player, or is a companion.</returns>
    public static bool IsSupported(OfflinePlayer bot) => bot.IsTeamMember || BotCompanions.IsCompanion(bot);

    /// <summary>
    /// Finds the merchant who sells what the bot would buy next.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The merchant, or <c>null</c> if the bot needs nothing, or can't pay for it.</returns>
    public static MonsterDefinition? FindNextMerchant(OfflinePlayer bot) => PlanNextPurchase(bot, new HashSet<Item>())?.Merchant;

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
    /// which changes its inventory (see <see cref="OfflinePlayer.PendingBotActions"/>).
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The number of bought items.</returns>
    public static async ValueTask<int> SupplyAsync(OfflinePlayer bot)
    {
        if (bot.Inventory is null || !bot.IsAlive)
        {
            return 0;
        }

        var bought = new List<Item>();
        var refused = new HashSet<Item>();
        while (bought.Count < MaximumPurchases && PlanNextPurchase(bot, refused) is { } purchase)
        {
            if (await BuyAsync(bot, purchase.Goods).ConfigureAwait(false))
            {
                bought.Add(purchase.Goods);
            }
            else
            {
                refused.Add(purchase.Offer);
            }
        }

        if (IsSupported(bot))
        {
            await BlessGearAsync(bot).ConfigureAwait(false);
        }

        if (bought.Count > 0)
        {
            bot.Logger.LogInformation("Bot '{Name}' ({Class}, level {Level}) bought {Items}.", bot.Name, bot.SelectedCharacter?.CharacterClass?.Name, bot.Level, string.Join(", ", bought.Select(item => $"{item.Definition!.Name} +{item.Level}")));
            bot.GameContext.PlugInManager.GetPlugInPoint<IBotShoppedPlugIn>()?.BotShopped(bot, bought);
        }

        return bought.Count;
    }

    private static IEnumerable<(MonsterDefinition Merchant, Item Offer)> GetOffers(OfflinePlayer bot)
        => bot.GameContext.Configuration.Monsters
            .Where(monster => monster is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore.Items.Count: > 0 })
            .SelectMany(monster => monster.MerchantStore!.Items.Select(item => (Merchant: monster, Offer: item)));

    private static (MonsterDefinition Merchant, Item Offer, Item Goods)? PlanNextPurchase(OfflinePlayer bot, IReadOnlySet<Item> refused)
    {
        if (bot.SelectedCharacter?.CharacterClass is not { } characterClass || bot.Inventory is not { } inventory)
        {
            return null;
        }

        var offers = GetOffers(bot)
            .Where(entry => entry.Offer.Definition is { IsActive: true } definition
                            && definition.QualifiedCharacters.Contains(characterClass)
                            && !refused.Contains(entry.Offer))
            .ToList();

        foreach (var (merchant, offer) in offers)
        {
            if (BotSkillHandler.WantsSkillItem(bot, offer)
                && inventory.Items.All(item => item.Definition != offer.Definition)
                && CanPay(bot, offer))
            {
                return (merchant, offer, offer);
            }
        }

        // Rewards of events, like the weapons of the archangel, are strong and require little, so every bot of a
        // class would end up with the same one.
        var gear = offers
            .Where(entry => entry.Offer.Definition is { Group: <= LastGearGroup, DropsFromMonsters: true })
            .GroupBy(entry => Math.Max(entry.Offer.Definition!.Group, LastWeaponGroup))
            .OrderBy(kind => kind.Key);
        foreach (var kind in gear)
        {
            var upgrades = kind
                .Select(entry => (entry.Merchant, entry.Offer, Goods: GetGoods(bot, entry.Offer)))
                .Select(entry => (entry.Merchant, entry.Offer, entry.Goods, Gain: BotEquipmentHandler.GetGain(bot, entry.Goods)))
                .Where(upgrade => upgrade.Gain >= MinimumGain && CanPay(bot, upgrade.Goods))
                .ToList();
            if (upgrades.Count == 0)
            {
                continue;
            }

            var requiredGain = upgrades.Max(upgrade => upgrade.Gain) - ChoiceTolerance;
            var choice = upgrades
                .Where(upgrade => upgrade.Gain >= requiredGain)
                .OrderBy(upgrade => GetTaste(bot.Name, upgrade.Offer.Definition!))
                .ThenByDescending(upgrade => upgrade.Gain)
                .First();
            return (choice.Merchant, choice.Offer, choice.Goods);
        }

        return null;
    }

    /// <summary>
    /// Gets what the bot gets for the offer: a supported bot gets the item upgraded as far as it can wear it.
    /// </summary>
    private static Item GetGoods(OfflinePlayer bot, Item offer)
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
            if (BotEquipmentHandler.IsUpgradeFor(bot, upgraded))
            {
                return upgraded;
            }
        }

        return offer;
    }

    /// <summary>
    /// Gets how much the bot likes the look of an item, the lower the better. It's the same for all parts of an
    /// armor set, so that the bot doesn't mix them up.
    /// </summary>
    private static uint GetTaste(string botName, ItemDefinition definition)
    {
        // The hash code of a string differs after each start of the server.
        var hash = botName.Aggregate(17u, (current, character) => unchecked((current * 31) + character));
        return unchecked((hash ^ ((uint)definition.Number * 2654435761u)) * 2246822519u) >> 8;
    }

    private static bool CanPay(OfflinePlayer bot, Item goods)
        => IsSupported(bot) || PriceCalculator.CalculateFinalBuyingPrice(goods) + MoneyReserve <= bot.Money;

    private static void ProvideMoney(OfflinePlayer bot, int amount)
    {
        if (bot.Money < amount)
        {
            _ = bot.TryAddMoney(amount - bot.Money);
        }
    }

    private static async ValueTask<bool> BuyAsync(OfflinePlayer bot, Item goods)
    {
        if (await AddAsync(bot, goods).ConfigureAwait(false) is not { } item)
        {
            return false;
        }

        if (await TryUseAsync(bot, item).ConfigureAwait(false))
        {
            return true;
        }

        await bot.DestroyInventoryItemAsync(item).ConfigureAwait(false);
        _ = bot.TryAddMoney(GetPrice(bot, goods));
        return false;
    }

    private static int GetPrice(OfflinePlayer bot, Item goods)
        => (int)Math.Min(PriceCalculator.CalculateFinalBuyingPrice(goods), bot.GameContext.Configuration.MaximumInventoryMoney);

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
    private static async ValueTask BlessGearAsync(OfflinePlayer bot)
    {
        var bless = ItemConstants.JewelOfBless;
        if (GetOffers(bot).FirstOrDefault(entry => entry.Offer.Definition is { } definition && new ItemIdentifier(definition.Number, definition.Group) == bless).Offer is not { } offer)
        {
            return;
        }

        var needed = bot.Inventory!.Items
            .Where(item => item.ItemSlot < InventoryConstants.EquippableSlotsCount && item.CanLevelBeUpgraded() && item.Level < SupportedItemLevels[0])
            .Sum(item => SupportedItemLevels[0] - item.Level);
        needed = Math.Min(needed, MaximumBlessPerVisit);
        var stock = BotJewelHandler.CountInStock(bot, bless);
        while (stock < needed && await AddAsync(bot, offer).ConfigureAwait(false) is not null)
        {
            stock++;
        }

        if (needed > 0)
        {
            await BotJewelHandler.TryUpgradeGearAsync(bot, needed).ConfigureAwait(false);
        }
    }

    private static async ValueTask<bool> TryUseAsync(OfflinePlayer bot, Item item)
    {
        if (item.Definition!.Group > LastGearGroup)
        {
            await BotSkillHandler.TryLearnSkillsAsync(bot).ConfigureAwait(false);
            return !bot.Inventory!.Items.Contains(item);
        }

        if (await BotEquipmentHandler.TryEquipAsync(bot, item).ConfigureAwait(false) is not { } replaced)
        {
            return false;
        }

        foreach (var oldItem in replaced)
        {
            var sellingPrice = PriceCalculator.CalculateSellingPrice(oldItem, oldItem.Durability());
            await bot.DestroyInventoryItemAsync(oldItem).ConfigureAwait(false);
            _ = bot.TryAddMoney((int)Math.Min(sellingPrice, int.MaxValue));
        }

        return true;
    }
}
