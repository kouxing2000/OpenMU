// <copyright file="BotJewelHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Drops;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;
using MUnique.OpenMU.GameLogic.PlayerActions.Items;

/// <summary>
/// Lets a bot invest its looted jewels into its own gear like a real player would: after a shopping
/// trip (a rare, safe moment in town), it takes a piece of equipment off, applies a Jewel of Bless,
/// Soul or Life through the regular <see cref="ItemConsumeAction"/> - the same validations, success
/// rates and failure penalties as for a human - and puts the piece back on.
/// The policy mirrors common player behavior: Bless (always succeeds) pushes the weakest equipped
/// piece towards +6, whether it has luck or not; Soul (50%, +25% with luck; a failure at +6 drops
/// the item to +5, from +7 on it resets it to +0) is only risked with a spare in stock, on plain
/// items only at +6 and up to +9 only on lucky ones; Life (50%, removes the option on failure) is
/// used sparingly on already upgraded gear. Only a couple of jewels are spent per trip, so the
/// upgrades trickle in over many visits like for a player instead of the whole hoard being burned
/// at once. The teammates of a player go further when jewels never fail, see <see cref="PerfectGearAsync"/>.
/// </summary>
internal static class BotJewelHandler
{
    /// <summary>
    /// The jewels a bot has a use for: it upgrades its own gear with Bless, Soul and Life (see the policy
    /// above), and spends Chaos together with Bless and Soul on the +10 ... +15 mixes at the chaos machine
    /// (see <see cref="BotChaosMachineHandler"/>). Everything else - Creation, Guardian, Gemstone, Harmony,
    /// the refine stones - is only spendable by trading or by other craftings, which a bot does not do.
    /// </summary>
    internal static readonly ItemIdentifier[] UsableJewels =
    [
        ItemConstants.JewelOfBless,
        ItemConstants.JewelOfSoul,
        ItemConstants.JewelOfLife,
        ItemConstants.JewelOfChaos,
    ];

    /// <summary>
    /// Jewels a bot may still be carrying from before but can never spend (see <see cref="UsableJewels"/>).
    /// They are not picked up anymore, so this is about clearing out what is already in the backpack.
    /// </summary>
    internal static readonly ItemIdentifier[] UnusableJewels =
    [
        ItemConstants.JewelOfCreation,
        ItemConstants.JewelOfGuardian,
        ItemConstants.Gemstone,
        ItemConstants.JewelOfHarmony,
        ItemConstants.LowerRefineStone,
        ItemConstants.HigherRefineStone,
    ];

    /// <summary>
    /// Jewels of Bless per shopping trip. Each kind has its OWN budget on purpose: with one shared
    /// budget the Bless rule - which has a target whenever any equipped piece is below +6, and a swapped
    /// in piece arrives at the level it dropped with - consumed every use, every trip, and the Soul and
    /// Life rules below were never reached at all.
    /// </summary>
    private const int MaxBlessPerTrip = 2;

    /// <summary>Jewels of Soul per shopping trip.</summary>
    private const int MaxSoulPerTrip = 1;

    /// <summary>Jewels of Life per shopping trip.</summary>
    private const int MaxLifePerTrip = 1;

    /// <summary>Safety net for the planning loop; the per-kind budgets are the real limit.</summary>
    private const int MaxUsesPerTrip = MaxBlessPerTrip + MaxSoulPerTrip + MaxLifePerTrip;

    /// <summary>The Jewel of Bless upgrades item levels 0..5 (see <c>BlessJewelConsumeHandlerPlugIn</c>).</summary>
    private const byte BlessMaxTargetLevel = 5;

    /// <summary>Souls are never spent below +6 - that range is Bless territory (safe and cheap).</summary>
    private const byte SoulMinTargetLevel = 6;

    /// <summary>
    /// Without luck a Soul is only risked at +6, where a failure merely drops the item to +5 (a Bless
    /// restores that): from +7 on, a failed Soul resets the item to +0
    /// (<c>ResetToLevel0WhenFailMinLevel</c> in <c>SoulJewelConsumeHandlerPlugIn</c>), and at the base
    /// 50% success rate that gamble wipes gear more often than not.
    /// </summary>
    private const byte SoulMaxTargetLevelPlain = 6;

    /// <summary>
    /// With luck (+25% success) the Soul may be risked up to +8, so lucky items can reach the jewel
    /// ceiling of +9 (<c>MaximumLevel</c> in <c>SoulJewelConsumeHandlerPlugIn</c>).
    /// </summary>
    private const byte SoulMaxTargetLevelLucky = 8;

    /// <summary>Only risk a Soul with at least this many in stock - one failure must not wipe out the reserve.</summary>
    private const int MinSoulStock = 2;

    /// <summary>Life is only worth risking on gear which already proved worth upgrading.</summary>
    private const byte LifeMinTargetLevel = 6;

    /// <summary>Only risk a Life with at least this many in stock.</summary>
    private const int MinLifeStock = 2;

    /// <summary>Fallback stock per kind when the bot feature has no configuration at hand.</summary>
    private const int DefaultJewelStockPerKind = 10;

    private static readonly ItemConsumeAction ConsumeAction = new();
    private static readonly MoveItemAction MoveAction = new();

    /// <summary>
    /// Spends a few looted jewels on the bot's own equipment. Call this
    /// right after a finished merchant trade: the bot stands in the safezone, the NPC dialog is closed
    /// (player state is back at <c>EnteredWorld</c>, which the consume handlers require), and the
    /// navigator's shopping cooldown provides the rare, player-like cadence.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="maximumBless">The highest number of Jewels of Bless to use.</param>
    /// <returns>The number of used jewels.</returns>
    public static async ValueTask<int> TryUpgradeGearAsync(OfflinePlayer player, int maximumBless = MaxBlessPerTrip)
    {
        if (player.Inventory is null)
        {
            return 0;
        }

        var uses = 0;
        var blessLeft = maximumBless;
        var soulLeft = MaxSoulPerTrip;
        var lifeLeft = MaxLifePerTrip;
        while (uses < MaxUsesPerTrip - MaxBlessPerTrip + maximumBless && PlanNextUse(player, blessLeft, soulLeft, lifeLeft) is { } plan)
        {
            if (await ApplyJewelsAsync(player, plan.Target, plan.Jewel, () => ValueTask.FromResult<Item?>(null)).ConfigureAwait(false) == 0)
            {
                break;
            }

            uses++;
            if (IsJewel(plan.Jewel, ItemConstants.JewelOfBless))
            {
                blessLeft--;
            }
            else if (IsJewel(plan.Jewel, ItemConstants.JewelOfSoul))
            {
                soulLeft--;
            }
            else
            {
                lifeLeft--;
            }
        }

        if (uses > 0)
        {
            await SaveAsync(player).ConfigureAwait(false);
        }

        return uses;
    }

    /// <summary>
    /// Upgrades the worn gear with Jewels of Soul and of Life as far as it's worth it for the level of the bot (see
    /// <see cref="GetGoal"/>), and as the jewels and its stats go. It finishes the weapon first, and then piece after piece.
    /// It only does that when jewels never fail (see <see cref="GuaranteedSuccessFeaturePlugIn"/>).
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="buyJewelAsync">Buys a jewel of the given kind, if the bot has the money for it.</param>
    /// <returns>The number of used jewels.</returns>
    public static async ValueTask<int> PerfectGearAsync(OfflinePlayer player, Func<ItemIdentifier, ValueTask<Item?>> buyJewelAsync)
    {
        var uses = 0;
        foreach (var (target, kind) in GetPerfectibleGear(player).ToList())
        {
            if (await GetJewelAsync().ConfigureAwait(false) is { } jewel)
            {
                uses += await ApplyJewelsAsync(player, target, jewel, GetJewelAsync).ConfigureAwait(false);
            }

            async ValueTask<Item?> GetJewelAsync()
                => !CanImprove(player, target, kind)
                    ? null
                    : player.Inventory!.Items.FirstOrDefault(item => IsJewel(item, kind)) ?? await buyJewelAsync(kind).ConfigureAwait(false);
        }

        if (uses > 0)
        {
            await SaveAsync(player).ConfigureAwait(false);
        }

        return uses;
    }

    /// <summary>
    /// Upgrades an item of the backpack until it's better than what the bot wears, or until there are no more jewels.
    /// It only does that when jewels never fail.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item in its backpack.</param>
    /// <param name="buyJewelAsync">Buys a jewel of the given kind, if the bot has the money for it.</param>
    /// <returns>The number of used jewels.</returns>
    public static async ValueTask<int> UpgradeForWearingAsync(OfflinePlayer player, Item item, Func<ItemIdentifier, ValueTask<Item?>> buyJewelAsync)
    {
        var highestLevel = GetHighestCopy(player, item).Level;
        var uses = GuaranteedSuccessFeaturePlugIn.IsActive(player)
            ? await UseJewelsAsync(player, item, await GetJewelAsync().ConfigureAwait(false), GetJewelAsync).ConfigureAwait(false)
            : 0;
        if (uses > 0)
        {
            await SaveAsync(player).ConfigureAwait(false);
        }

        return uses;

        async ValueTask<Item?> GetJewelAsync()
        {
            if (item.Level >= highestLevel || BotEquipmentHandler.IsUpgradeFor(player, item))
            {
                return null;
            }

            var kind = item.Level <= BlessMaxTargetLevel ? ItemConstants.JewelOfBless : ItemConstants.JewelOfSoul;
            return player.Inventory!.Items.FirstOrDefault(jewel => IsJewel(jewel, kind)) ?? await buyJewelAsync(kind).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets how far it's worth to upgrade the gear. A character replaces what it wears at a low level soon, so only the
    /// gear of the highest level gets everything. What it replaces very soon, doesn't get any of it (see <see cref="BotUpgradePlanner.IsSoonOutgrown"/>).
    /// </summary>
    /// <param name="level">The level of the bot.</param>
    /// <returns>The item level, and the level of its option; each one of these counts 4 for most items.</returns>
    internal static (byte ItemLevel, int OptionLevel) GetGoal(int level)
        => level switch
        {
            >= 400 => (15, 7),
            >= 200 => (9, 4),
            _ => (7, 3),
        };

    /// <summary>
    /// Gets a copy of the item with the highest level which the bot can reach with jewels, and still wear.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item.</param>
    /// <returns>The copy, or the item itself, if it can't be upgraded.</returns>
    internal static Item GetHighestCopy(Player player, Item item)
    {
        var highestLevel = GetHighestSoulLevel(player);
        while (item.CanLevelBeUpgraded()
               && item.Level < Math.Min(item.Definition!.MaximumItemLevel, highestLevel)
               && StaysWearable(player, item))
        {
            item = BotGearPlanner.UpgradedCopy(item);
        }

        return item;
    }

    /// <summary>
    /// Gets the worn gear which <see cref="PerfectGearAsync"/> can still improve, and the jewel for it.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <returns>The gear and the kind of the jewel, in the order in which the bot improves it.</returns>
    internal static IEnumerable<(Item Target, ItemIdentifier Jewel)> GetPerfectibleGear(Player player)
        => GetPartsForTreasures(player).Concat(GetUpgradableGear(player));

    /// <summary>
    /// Gets the parts of the light armor of a pure supporter which should become excellent or ancient, and the jewel
    /// for it. The merchants don't sell such an armor, but everything which is needed to make it.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <returns>The parts and the kind of the jewel.</returns>
    internal static IEnumerable<(Item Target, ItemIdentifier Jewel)> GetPartsForTreasures(Player player)
    {
        if (!BotBuild.IsPureSupporter(player) || player.Inventory is not { } inventory)
        {
            return [];
        }

        var jewel = BotStyle.PrefersAncientSet(player.Name) ? ItemConstants.JewelOfAncients : ItemConstants.JewelOfElevation;
        return inventory.Items
            .Where(item => item.ItemSlot >= InventoryConstants.HelmSlot && item.ItemSlot <= InventoryConstants.BootsSlot && CanImprove(player, item, jewel))
            .OrderBy(item => item.ItemSlot)
            .Select(item => (item, jewel));
    }

    /// <summary>
    /// Picks the next (jewel, equipped target item) pair according to the player-like policy, or
    /// <c>null</c> when nothing sensible is left to do. Pure decision logic - exposed for unit tests.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="blessLeft">How many Jewels of Bless may still be used this trip.</param>
    /// <param name="soulLeft">How many Jewels of Soul may still be used this trip.</param>
    /// <param name="lifeLeft">How many Jewels of Life may still be used this trip.</param>
    internal static (Item Jewel, Item Target)? PlanNextUse(Player player, int blessLeft, int soulLeft, int lifeLeft)
    {
        if (player.Inventory is not { } inventory)
        {
            return null;
        }

        var backpack = inventory.Items.Where(i => i.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex).ToList();
        var equipped = inventory.Items
            .Where(i => i.ItemSlot <= InventoryConstants.LastEquippableItemSlotIndex
                        && i.Definition?.IsAmmunition == false)
            .ToList();

        var blessStock = backpack.Where(i => IsJewel(i, ItemConstants.JewelOfBless)).ToList();
        var soulStock = backpack.Where(i => IsJewel(i, ItemConstants.JewelOfSoul)).ToList();
        var lifeStock = backpack.Where(i => IsJewel(i, ItemConstants.JewelOfLife)).ToList();

        // 1. Bless - free progress: push the weakest equipped piece towards +6.
        if (blessLeft > 0
            && blessStock.Count > 0
            && equipped.Where(i => i.CanLevelBeUpgraded() && i.Level <= BlessMaxTargetLevel && StaysWearable(player, i))
                .OrderBy(i => i.Level)
                .FirstOrDefault() is { } blessTarget)
        {
            return (blessStock[0], blessTarget);
        }

        if (player is OfflinePlayer bot && BotOutfitter.IsSupported(bot) && GuaranteedSuccessFeaturePlugIn.IsActive(bot))
        {
            return null; // PerfectGearAsync uses the other jewels, also the found ones, and knows when it's enough.
        }

        // 2. Soul - risky: only with a spare in stock, and only where the possible loss is bearable -
        // items without luck stop at +6 -> +7 (see SoulMaxTargetLevelPlain), lucky ones may go for +9.
        if (soulLeft > 0
            && soulStock.Count >= MinSoulStock
            && equipped.Where(i => i.CanLevelBeUpgraded()
                                   && i.Level >= SoulMinTargetLevel
                                   && i.Level <= (HasLuck(i) ? SoulMaxTargetLevelLucky : SoulMaxTargetLevelPlain)
                                   && StaysWearable(player, i))
                .OrderByDescending(HasLuck)
                .ThenBy(i => i.Level)
                .FirstOrDefault() is { } soulTarget)
        {
            return (soulStock[0], soulTarget);
        }

        // 3. Life - sparingly: at most one per trip, only on gear that is already +6 or better, and which
        // takes a higher option: otherwise the piece would come off for nothing on every trip. The bot
        // has to meet the requirements of the piece with the higher option, because that one goes back on.
        // It needs more strength, so the bots took pieces off which they couldn't wear anymore.
        if (lifeLeft > 0
            && lifeStock.Count >= MinLifeStock
            && equipped.Where(i => i.IsWearable()
                                   && i.Level >= LifeMinTargetLevel
                                   && GetCopyWithHigherOption(i) is { } copy
                                   && BotGearPlanner.MeetsRequirementsOnBaseStats(player, copy))
                .OrderByDescending(i => i.Level)
                .FirstOrDefault() is { } lifeTarget)
        {
            return (lifeStock[0], lifeTarget);
        }

        return null;
    }

    /// <summary>
    /// Whether the bot carries jewels it should get rid of at a merchant: any it cannot use at all, or
    /// more of a usable kind than its stock limit. Deliberately cheap - the trip planner asks this on
    /// every check, so unlike the full junk scan it must not plan equipment swaps.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <returns><c>True</c>, if there is jewel surplus to sell.</returns>
    internal static bool HasSurplus(Player player)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        var counts = new Dictionary<ItemIdentifier, int>();
        foreach (var item in inventory.Items)
        {
            if (item.ItemSlot < InventoryConstants.EquippableSlotsCount
                || item.Definition is not { } definition)
            {
                continue;
            }

            var identifier = new ItemIdentifier(definition.Number, definition.Group);
            if (UnusableJewels.Contains(identifier))
            {
                return true;
            }

            if (!UsableJewels.Contains(identifier))
            {
                continue;
            }

            var count = counts.GetValueOrDefault(identifier) + 1;
            if (count > GetStockLimit(player, identifier))
            {
                return true;
            }

            counts[identifier] = count;
        }

        return false;
    }

    /// <summary>
    /// Whether the bot has a jewel it could spend on its gear right now. Jewels are only used at the
    /// end of a merchant trip - the rare, safe, player-like moment for it - so the trip planner asks
    /// this to decide whether a visit is worth making at all.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <returns><c>True</c>, if an upgrade is pending.</returns>
    internal static bool HasPendingUpgrade(Player player)
        => PlanNextUse(player, MaxBlessPerTrip, MaxSoulPerTrip, MaxLifePerTrip) is not null;

    /// <summary>
    /// Whether the bot still has room in its stock for this jewel - the pickup handler asks before
    /// taking one from the ground, and the merchant trade asks to tell a working stock from surplus.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The jewel to judge.</param>
    /// <returns><c>True</c>, if it is a usable jewel and the stock is not full yet.</returns>
    internal static bool WantsMoreOf(Player player, Item item)
    {
        if (item.Definition is not { } definition)
        {
            return false;
        }

        var identifier = new ItemIdentifier(definition.Number, definition.Group);
        return UsableJewels.Contains(identifier)
               && CountInStock(player, identifier) < GetStockLimit(player, identifier);
    }

    /// <summary>
    /// Gets the configured number of jewels a bot keeps of each usable kind.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <returns>The stock limit per kind.</returns>
    internal static int GetStockLimit(Player player)
        => BotFeaturePlugIn.GetConfiguration(player.GameContext)?.GetEffectiveJewelStockPerKind()
           ?? DefaultJewelStockPerKind;

    /// <summary>
    /// Gets the number of jewels of the given kind a bot keeps: the configured stock, except for the
    /// Jewel of Chaos, which only a bot with a worn lucky piece it can still mix (see
    /// <see cref="BotChaosMachineHandler"/>) has a use for - for all the others it is a blocked
    /// backpack slot.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="identifier">The jewel kind.</param>
    /// <returns>The stock limit of that kind.</returns>
    internal static int GetStockLimit(Player player, ItemIdentifier identifier)
        => identifier == ItemConstants.JewelOfChaos && !BotChaosMachineHandler.HasMixablePiece(player)
            ? 0
            : GetStockLimit(player);

    /// <summary>
    /// Counts how many jewels of the given kind the bot carries.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="identifier">The jewel kind.</param>
    /// <returns>The number of jewels of that kind in the inventory.</returns>
    internal static int CountInStock(Player player, ItemIdentifier identifier)
        => player.Inventory?.Items.Count(i => IsJewel(i, identifier)) ?? 0;

    /// <summary>
    /// Gets by how many levels the bot could upgrade the item with the Jewels of Bless which it carries, and still wear it.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item.</param>
    /// <param name="maximumLevel">The level up to which the item should be upgraded.</param>
    /// <returns>The number of levels.</returns>
    internal static int GetReachableLevels(Player player, Item item, byte maximumLevel)
        => GetReachableLevels(player, item, maximumLevel, CountInStock(player, ItemConstants.JewelOfBless));

    /// <summary>
    /// Gets by how many levels the bot could upgrade the item with the given number of Jewels of Bless, and still wear it.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item.</param>
    /// <param name="maximumLevel">The level up to which the item should be upgraded.</param>
    /// <param name="jewels">The number of jewels.</param>
    /// <returns>The number of levels.</returns>
    internal static int GetReachableLevels(Player player, Item item, byte maximumLevel, int jewels)
    {
        var levels = 0;
        while (levels < jewels
               && item.Level < maximumLevel
               && item.Level <= BlessMaxTargetLevel
               && item.CanLevelBeUpgraded()
               && StaysWearable(player, item))
        {
            item = BotGearPlanner.UpgradedCopy(item);
            levels++;
        }

        return levels;
    }

    /// <summary>
    /// Whether the item carries the luck option.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>True</c>, if the item has luck.</returns>
    internal static bool HasLuck(Item item)
    {
        return item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Luck);
    }

    /// <summary>
    /// Applies jewels to one equipped item the way a player does it: take the piece off into a free
    /// backpack slot (the consume handlers refuse to modify equipped items), consume the jewels on it
    /// through the regular action, and wear the piece again - whatever the outcome, even a Soul
    /// failure's downgraded item goes back on.
    /// </summary>
    /// <returns>The number of jewels which were actually consumed.</returns>
    private static async ValueTask<int> ApplyJewelsAsync(OfflinePlayer player, Item target, Item firstJewel, Func<ValueTask<Item?>> getNextJewelAsync)
    {
        var inventory = player.Inventory!;
        var equipSlot = target.ItemSlot;

        // A free slot is not enough - the piece needs a hole of its SIZE (a 2x3 armor does not fit into
        // the 1x1 gap a jewel left behind), which is exactly what CheckInvSpace answers.
        if (inventory.CheckInvSpace(target) is not { } freeSlot
            || freeSlot <= InventoryConstants.LastEquippableItemSlotIndex)
        {
            return 0;
        }

        await MoveAction.MoveItemAsync(player, equipSlot, Storages.Inventory, freeSlot, Storages.Inventory).ConfigureAwait(false);
        if (inventory.GetItem(freeSlot) != target)
        {
            // The unequip was rejected - don't force it.
            return 0;
        }

        var consumed = 0;
        try
        {
            consumed = await UseJewelsAsync(player, target, firstJewel, getNextJewelAsync).ConfigureAwait(false);
        }
        finally
        {
            // Wear the piece again in any case; the move action re-checks the requirements itself.
            await MoveAction.MoveItemAsync(player, freeSlot, Storages.Inventory, equipSlot, Storages.Inventory).ConfigureAwait(false);
        }

        if (inventory.GetItem(equipSlot) != target)
        {
            // The planner only picks pieces the bot can wear, so this points to a gap in its checks.
            player.Logger.LogWarning("Bot '{Name}' could not put '{Item}' on again after using '{Jewel}'.", player.Name, target, firstJewel.Definition?.Name);
        }

        return consumed;
    }

    /// <summary>
    /// Consumes jewels on an item of the backpack, until there is no next one, or the item doesn't take it.
    /// </summary>
    /// <returns>The number of jewels which were actually consumed.</returns>
    private static async ValueTask<int> UseJewelsAsync(OfflinePlayer player, Item target, Item? firstJewel, Func<ValueTask<Item?>> getNextJewelAsync)
    {
        var consumed = 0;
        var levelBefore = target.Level;
        for (var jewel = firstJewel; jewel is not null; jewel = await getNextJewelAsync().ConfigureAwait(false))
        {
            var jewelSlot = jewel.ItemSlot;
            await ConsumeAction.HandleConsumeRequestAsync(player, jewelSlot, target.ItemSlot, FruitUsage.Undefined).ConfigureAwait(false);
            if (player.Inventory!.GetItem(jewelSlot) == jewel)
            {
                break;
            }

            consumed++;
        }

        if (consumed > 0)
        {
            player.Logger.LogDebug(
                "Bot '{Name}' used {Count} jewels, first a '{Jewel}', on '{Item}': level {Before} -> {After}.",
                player.Name,
                consumed,
                firstJewel!.Definition?.Name,
                target,
                levelBefore,
                target.Level);
        }

        return consumed;
    }

    /// <summary>
    /// Persists the outcome right away like after a bot reset - a rolled Soul/Life outcome shouldn't be
    /// replayable by losing it to a crash before the next periodic save.
    /// </summary>
    private static async ValueTask SaveAsync(OfflinePlayer player)
    {
        try
        {
            await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "Couldn't save bot '{Name}' right after using jewels; the periodic save will retry.", player.Name);
        }
    }

    private static IEnumerable<(Item Target, ItemIdentifier Jewel)> GetUpgradableGear(Player player)
        => GuaranteedSuccessFeaturePlugIn.IsActive(player)
           && player.Inventory is { } inventory
           && (player is not OfflinePlayer bot || !BotBuild.IsPureSupporter(player) || BotOutfitter.IsSupported(bot))
            ? inventory.Items
                .Where(item => item.ItemSlot <= InventoryConstants.LastEquippableItemSlotIndex && item.Definition?.IsAmmunition == false)
                .OrderBy(item => item.ItemSlot)
                .SelectMany(item => new[] { (Target: item, Jewel: ItemConstants.JewelOfSoul), (Target: item, Jewel: ItemConstants.JewelOfLife) })
                .Where(entry => CanImprove(player, entry.Target, entry.Jewel))
            : [];

    /// <summary>
    /// Determines whether the jewel, which never fails, improves the worn piece, and the bot can still wear it afterwards.
    /// </summary>
    private static bool CanImprove(Player player, Item item, ItemIdentifier jewel)
    {
        if (jewel == ItemConstants.JewelOfAncients && item.IsAncient())
        {
            // A second jewel changes it into a part of the other set.
            return !item.IsExcellent()
                   && item.Definition!.PossibleItemSetGroups.Count(DropRules.HasAncientOption) > 1
                   && BotGearPlanner.GetWantedAncientSet(item.Definition) is { } wantedSet
                   && item.ItemSetGroups.All(part => part.AncientSetDiscriminator == 0 || !wantedSet.Items.Contains(part));
        }

        if (jewel == ItemConstants.JewelOfAncients || jewel == ItemConstants.JewelOfElevation)
        {
            return item.SocketCount == 0
                   && BotGearPlanner.GetTreasureCopy(item, jewel == ItemConstants.JewelOfAncients) is { } treasure
                   && BotGearPlanner.MeetsRequirementsOnBaseStats(player, treasure);
        }

        if (item.Level < SoulMinTargetLevel)
        {
            return false; // The Jewels of Bless come first.
        }

        var goal = GetGoal(player.Level);
        if (jewel == ItemConstants.JewelOfSoul)
        {
            return item.CanLevelBeUpgraded()
                   && item.Level < Math.Min(goal.ItemLevel, Math.Min(item.Definition!.MaximumItemLevel, GetHighestSoulLevel(player)))
                   && StaysWearable(player, item)
                   && !BotUpgradePlanner.IsSoonOutgrown(player, item);
        }

        return item.IsWearable()
               && GetCopyWithHigherOption(item) is { } copy
               && copy.ItemOptions.First(link => link.ItemOption?.OptionType == ItemOptionTypes.Option).Level <= goal.OptionLevel
               && BotGearPlanner.MeetsRequirementsOnBaseStats(player, copy)
               && !BotUpgradePlanner.IsSoonOutgrown(player, item);
    }

    /// <summary>Gets the highest item level which a Jewel of Soul reaches on this server.</summary>
    private static int GetHighestSoulLevel(Player player)
        => 1 + (player.GameContext.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(ItemConstants.JewelOfSoul) is SoulJewelConsumeHandlerPlugIn { Configuration: { } configuration }
            ? configuration.MaximumLevel
            : SoulMaxTargetLevelLucky);

    /// <summary>
    /// Gets a copy of the item as it would be after one more Jewel of Life, or <c>null</c> if the jewel can't improve it.
    /// The option of a weapon or an armor raises its requirements.
    /// </summary>
    private static Item? GetCopyWithHigherOption(Item item)
    {
        var copy = new TemporaryItem();
        copy.AssignValues(item);
        if (copy.ItemOptions.FirstOrDefault(link => link.ItemOption?.OptionType == ItemOptionTypes.Option) is { } optionLink)
        {
            optionLink.Level++;
            return CanOptionGrow(item) ? copy : null;
        }

        var option = item.Definition!.PossibleItemOptions
            .SelectMany(definition => definition.PossibleOptions)
            .FirstOrDefault(option => option.OptionType == ItemOptionTypes.Option && option.LevelDependentOptions.Any());
        if (option is null)
        {
            return null;
        }

        copy.ItemOptions.Add(new ItemOptionLink { ItemOption = option, Level = 1 });
        return copy;
    }

    private static bool IsJewel(Item item, ItemIdentifier identifier)
    {
        return item.Definition is { } definition
               && identifier == new ItemIdentifier(definition.Number, definition.Group);
    }

    /// <summary>
    /// Whether the bot could still wear the piece one level up - it takes the piece off for the jewel and
    /// has to put it back on; a piece it can't wear anymore ends up sold as junk.
    /// </summary>
    private static bool StaysWearable(Player player, Item item)
        => BotGearPlanner.MeetsRequirementsOnBaseStats(player, BotGearPlanner.UpgradedCopy(item));

    /// <summary>
    /// Whether a Jewel of Life could still raise the option of the piece - the same check as the
    /// consume handler (<c>ItemUpgradeConsumeHandlerPlugIn</c>). A piece without the option yet counts
    /// as able to take one; that stays the consume handler's call.
    /// </summary>
    private static bool CanOptionGrow(Item item)
    {
        if (item.ItemOptions.FirstOrDefault(o => o.ItemOption?.OptionType == ItemOptionTypes.Option) is not { } link)
        {
            return true;
        }

        return link.ItemOption?.LevelDependentOptions.Any(o => o.Level > link.Level && o.RequiredItemLevel <= item.Level) ?? false;
    }
}
