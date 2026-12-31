// <copyright file="BotEquipmentHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Items;

/// <summary>
/// Lets a bot progress its equipment like a real player: dropped gear is evaluated before pickup
/// (see <see cref="IsUpgradeFor"/>, used by the offline <see cref="ItemPickupHandler"/>), and looted
/// upgrades are periodically equipped; the replaced piece goes into the backpack and is sold on the next
/// shopping trip, so the backpack does not silt up with junk. All moves go through the regular
/// <see cref="MoveItemAction"/>, which enforces the same class- and stat-requirements as for a human
/// player - including which hand a weapon needs (see <see cref="ItemExtensions.ConflictsWithEquippedHands"/>).
/// </summary>
internal static class BotEquipmentHandler
{
    /// <summary>A candidate must beat the equipped piece by at least this score margin to be worth swapping.</summary>
    private const int UpgradeScoreMargin = 1;

    /// <summary>What each item level is worth.</summary>
    private const int LevelWorth = 3;

    /// <summary>
    /// What an excellent item is worth beside its options. The game counts it as an item which drops this many levels
    /// later, too (see <see cref="GameConfiguration.ExcellentDropLevelBonus"/>): its bonus to the base values is about
    /// as good as the upgrade of a normal item to +7 or +8.
    /// </summary>
    private const int ExcellentWorth = 25;

    /// <summary>What an ancient item is worth more (see <see cref="GameConfiguration.AncientDropLevelBonus"/>).</summary>
    private const int AncientWorth = 30;

    /// <summary>What each excellent option of a weapon, shield or armor is worth.</summary>
    private const int ExcellentOptionWorth = 5;

    /// <summary>What each excellent option of a ring or pendant is worth. They hardly have anything else.</summary>
    private const int ExcellentJewelryOptionWorth = 12;

    /// <summary>The highest item group which is a weapon (0 sword, 1 axe, 2 mace, 3 spear, 4 bow, 5 staff).</summary>
    private const byte LastWeaponGroup = 5;

    /// <summary>The highest item group of the weapons, shields and armors.</summary>
    private const byte LastGearGroup = 11;

    /// <summary>The item group of the shields.</summary>
    private const byte ShieldGroup = 6;

    /// <summary>The highest level which an item reaches with Jewels of Bless.</summary>
    private const byte HighestBlessLevel = 6;

    /// <summary>The highest level of an item which the bot gives up for a treasure without any upgrade. Each level above it adds a lot more.</summary>
    private const byte HighestReplacedLevel = 9;

    /// <summary>The item group of the bows, the crossbows and their ammunition.</summary>
    private const byte BowGroup = 4;

    /// <summary>The number of the bolts, which belong to a crossbow.</summary>
    private const short BoltNumber = 7;

    /// <summary>The number of the arrows, which belong to a bow.</summary>
    private const short ArrowNumber = 15;

    private static readonly MoveItemAction MoveAction = new();

    /// <summary>
    /// Determines whether the dropped item would be an upgrade over the bot's currently equipped gear,
    /// so the pickup handler only collects items worth carrying.
    /// </summary>
    /// <param name="player">The bot player which would wear the item.</param>
    /// <param name="item">The dropped item to evaluate.</param>
    public static bool IsUpgradeFor(Player player, Item item)
    {
        return TryPlanSwap(player, item) is not null;
    }

    /// <summary>
    /// Gets how much better the item is than what the bot would take off for it.
    /// </summary>
    /// <param name="player">The bot player which would wear the item.</param>
    /// <param name="item">The item.</param>
    /// <returns>The difference of the scores, or 0 if the bot would not wear the item.</returns>
    public static int GetGain(Player player, Item item)
        => TryPlanSwap(player, item) is { } plan
            ? GetScore(item) - (IsFirstWeapon(player.Inventory!, item.Definition!) ? 0 : plan.Removed.Sum(GetScore))
            : 0;

    /// <summary>
    /// Gets the weapon with which the bot fights. A shield, ammunition, or something else for the other hand is none.
    /// </summary>
    /// <param name="inventory">The inventory of the bot.</param>
    /// <returns>The weapon, or <c>null</c> if it has none.</returns>
    public static Item? GetWeapon(IStorage inventory)
        => new[] { InventoryConstants.LeftHandSlot, InventoryConstants.RightHandSlot }
            .Select(inventory.GetItem)
            .FirstOrDefault(item => item?.Definition is { Group: <= LastWeaponGroup, IsAmmunition: false } definition && !BotGearPlanner.IsForOtherHand(definition));

    /// <summary>
    /// Determines whether the bot wants a treasure: because it's better right away, or because it's worth to
    /// make it better in town, see <see cref="PlanTreasureSwap"/>.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the bot should take and keep it.</returns>
    public static bool IsWanted(OfflinePlayer bot, Item item) => PlanTreasureSwap(bot, item) is not null;

    /// <summary>
    /// Determines whether the bot already carries a treasure for the same place which isn't worse.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it doesn't need another one.</returns>
    public static bool CarriesBetter(OfflinePlayer bot, Item item)
        => bot.Inventory!.Items.Any(carried =>
            carried.ItemSlot >= InventoryConstants.EquippableSlotsCount
            && IsTreasure(carried)
            && GetTargetSlots(carried.Definition!).SequenceEqual(GetTargetSlots(item.Definition!))
            && GetBaseScore(carried) >= GetBaseScore(item)
            && IsWanted(bot, carried));

    /// <summary>
    /// Determines whether an item suits another bot better, when both would wear it. The gear which several classes share
    /// belongs to the classes with which everybody starts; the Magic Gladiator, the Dark Lord and the Rage Fighter have
    /// their own. Within these, the one with the weaker gear needs it more.
    /// </summary>
    /// <param name="other">The other bot.</param>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the other bot would wear it and should get it first.</returns>
    public static bool SuitsBetter(OfflinePlayer other, OfflinePlayer bot, Item item)
        => PlanTreasureSwap(other, item) is { } otherPlan
           && PlanTreasureSwap(bot, item) is { } plan
           && GetSuitability(other, otherPlan).CompareTo(GetSuitability(bot, plan)) > 0;

    /// <summary>
    /// Determines whether the item is an excellent or ancient weapon, shield or armor.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it's one of them.</returns>
    public static bool IsTreasure(Item item)
        => item.Definition?.Group <= LastGearGroup && (item.IsExcellent() || item.IsAncient());

    /// <summary>
    /// Determines whether an item is better than the one which the bot wears. A treasure drops without any upgrade, and
    /// the Jewels of Bless for it are cheap, so these levels don't count when only one of both is a treasure.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="worn">The worn item.</param>
    /// <returns><c>true</c>, if it's better.</returns>
    public static bool IsBetter(Item item, Item worn)
        => IsTreasure(item) == IsTreasure(worn)
            ? GetScore(item) > GetScore(worn)
            : GetScoreWithoutBless(item) > GetScoreWithoutBless(worn);

    /// <summary>
    /// Puts on an item of the backpack, if it's an upgrade.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item in its backpack.</param>
    /// <returns>The replaced items, which are in the backpack now; <c>null</c>, if the item wasn't put on.</returns>
    public static async ValueTask<IReadOnlyList<Item>?> TryEquipAsync(OfflinePlayer player, Item item)
    {
        if (player.Inventory is not { } inventory
            || TryPlanSwap(player, item) is not { } plan
            || !await TryApplySwapAsync(player, inventory, item, plan).ConfigureAwait(false))
        {
            return null;
        }

        await EnsureAmmunitionAsync(player).ConfigureAwait(false);
        return plan.Removed;
    }

    /// <summary>
    /// Puts on an item of the backpack because the bot wants it, no matter if it's better than what it wears.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item in its backpack.</param>
    /// <param name="slot">The slot where the bot wants to wear it.</param>
    /// <returns>The replaced items, which are in the backpack now; <c>null</c>, if the item wasn't put on.</returns>
    public static async ValueTask<IReadOnlyList<Item>?> TryEquipAsync(OfflinePlayer player, Item item, byte slot)
    {
        if (player.Inventory is not { } inventory || !CanWear(player, item))
        {
            return null;
        }

        var plan = new EquipSwap(slot, GetReplacedItems(inventory, item.Definition!, slot));
        if (!await TryApplySwapAsync(player, inventory, item, plan).ConfigureAwait(false))
        {
            return null;
        }

        await EnsureAmmunitionAsync(player).ConfigureAwait(false);
        return plan.Removed;
    }

    /// <summary>
    /// Determines whether the bot could wear the item, and whether it fits its fighting style.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the bot could wear it.</returns>
    public static bool CanWear(Player player, Item item)
        => item.Definition is { } definition
           && player.SelectedCharacter?.CharacterClass is { } characterClass
           && IsWearableCandidate(player, definition, characterClass)
           && player.CompliesRequirements(item);

    /// <summary>
    /// A rough, monotonic quality score of an equippable item: the definition's drop level tracks the
    /// gear tier, the item level its upgrades, and an excellent or ancient item has its extra worth.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The score.</returns>
    public static int GetScore(Item item)
    {
        if (item.Definition is not { } definition)
        {
            return 0;
        }

        var score = definition.DropLevel + (item.Level * LevelWorth);
        var isGear = definition.Group <= LastGearGroup;
        var excellentOptions = item.ItemOptions.Count(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent);
        if (excellentOptions > 0)
        {
            score += isGear
                ? ExcellentWorth + (excellentOptions * ExcellentOptionWorth)
                : excellentOptions * ExcellentJewelryOptionWorth;
        }

        if (item.IsAncient())
        {
            score += AncientWorth;
        }

        return score;
    }

    /// <summary>
    /// Refills the ammunition of a bow or crossbow which is running low, or puts a new stack into the other hand.
    /// </summary>
    /// <param name="player">The bot player.</param>
    public static async ValueTask EnsureAmmunitionAsync(OfflinePlayer player)
    {
        const byte refillBelow = 10;
        if (player.Inventory is not { } inventory)
        {
            return;
        }

        if (inventory.EquippedAmmunitionItem is { } ammo)
        {
            if (ammo.Durability < refillBelow && ammo.Definition is { } ammoDefinition)
            {
                ammo.Durability = Math.Max((byte)1, ammoDefinition.Durability);
            }

            return;
        }

        // An empty stack gets destroyed.
        if (inventory.EquippedItems.FirstOrDefault(i => i.Definition is { Group: BowGroup, IsAmmunition: false }) is not { } bow)
        {
            return;
        }

        var (number, targetSlot) = bow.ItemSlot == InventoryConstants.RightHandSlot
            ? (ArrowNumber, InventoryConstants.LeftHandSlot)
            : (BoltNumber, InventoryConstants.RightHandSlot);
        if (player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == BowGroup && d.Number == number) is not { } definition)
        {
            return;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = Math.Max((byte)1, definition.Durability);
        if (!await inventory.AddItemAsync(targetSlot, item).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Scans the bot's backpack for equippable upgrades and puts the best one on; the replaced piece
    /// stays in the backpack, where the next shopping trip sells it. A treasure gets the Jewels of Bless of the bot
    /// at once, because it drops without any upgrade.
    /// </summary>
    /// <param name="player">The bot player whose backpack is scanned.</param>
    public static async ValueTask TryEquipUpgradesAsync(OfflinePlayer player)
    {
        if (player.Inventory is not { } inventory)
        {
            return;
        }

        // Snapshot, because equipping mutates the item collection while we iterate.
        var backpackItems = inventory.Items
            .Where(i => i.ItemSlot >= InventoryConstants.EquippableSlotsCount)
            .ToList();

        foreach (var item in backpackItems)
        {
            if (TryPlanSwap(player, item) is not { } plan)
            {
                continue;
            }

            var levels = plan.Removed.Count > 0 ? GetExpectedLevels(player, item, plan.Removed.Max(removed => removed.Level)) : 0;
            if (await TryApplySwapAsync(player, inventory, item, plan).ConfigureAwait(false))
            {
                if (levels > 0)
                {
                    await BotJewelHandler.TryUpgradeGearAsync(player, levels).ConfigureAwait(false);
                }

                // One swap per pass keeps the work per tick small; the next pass picks up the rest.
                return;
            }
        }
    }

    /// <summary>
    /// Gets what an item is worth without its upgrades, which every item can get.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The score.</returns>
    internal static int GetBaseScore(Item item) => GetScore(item) - (item.Level * LevelWorth);

    /// <summary>
    /// Puts the planned piece on: the gear it replaces goes to the backpack first (an equip only works
    /// into a free slot), then the candidate is equipped through the regular <see cref="MoveItemAction"/>.
    /// If the engine refuses the equip after all - the requirements are checked against the TOTAL stats,
    /// which drop as soon as the old piece with its bonuses comes off - everything moved so far is put
    /// back on. Without that rollback the bot ended up with an empty slot, re-equipped the old piece on
    /// its next pass and started over: hundreds of swaps per hour, fighting without a weapon half of the
    /// time.
    /// </summary>
    /// <returns><c>true</c> if the candidate is now equipped.</returns>
    private static async ValueTask<bool> TryApplySwapAsync(OfflinePlayer player, IStorage inventory, Item item, EquipSwap plan)
    {
        if (plan.Removed.Any(removed => !player.CompliesRequirements(removed))
            && !BotGearPlanner.MeetsRequirementsOnBaseStats(player, item))
        {
            // It couldn't put the old piece on again, so it only takes it off when the new one fits for sure.
            return false;
        }

        var undo = new List<(Item Item, byte EquipSlot)>(2);
        foreach (var removed in plan.Removed)
        {
            if (inventory.CheckInvSpace(removed) is not { } freeSlot)
            {
                // No room of the item's SIZE in the backpack (a 2x3 armor needs a 2x3 hole).
                await RollbackAsync(player, undo).ConfigureAwait(false);
                return false;
            }

            var equipSlot = removed.ItemSlot;
            await MoveAction.MoveItemAsync(player, equipSlot, Storages.Inventory, freeSlot, Storages.Inventory).ConfigureAwait(false);
            if (inventory.GetItem(equipSlot) is not null)
            {
                player.Logger.LogDebug("Bot '{Name}' could not take off '{Item}' for a swap.", player.Name, removed);
                await RollbackAsync(player, undo).ConfigureAwait(false);
                return false;
            }

            undo.Add((removed, equipSlot));
        }

        await MoveAction.MoveItemAsync(player, item.ItemSlot, Storages.Inventory, plan.Slot, Storages.Inventory).ConfigureAwait(false);
        if (inventory.GetItem(plan.Slot) != item)
        {
            player.Logger.LogDebug("Bot '{Name}' could not equip '{Item}' - putting its old gear back on.", player.Name, item);
            await RollbackAsync(player, undo).ConfigureAwait(false);
            return false;
        }

        player.Logger.LogDebug(
            "Bot '{Name}' equipped '{New}'{Replaced}.",
            player.Name,
            item,
            plan.Removed.Count == 0 ? string.Empty : $" (replacing {string.Join(", ", plan.Removed.Select(r => $"'{r}'"))})");

        // The outgrown gear stays in the backpack and is SOLD on the next shopping trip (see
        // BotShoppingHandler.IsSellableJunk): dropping it on the ground littered the hunting grounds
        // with the bots' hand-me-downs, which the bots then picked up again - including the bot which
        // had just dropped the piece, whose persistence context still tracked it (an entity conflict on
        // the pickup). Selling it also feeds the Zen the bot restocks its potions with.
        return true;
    }

    private static async ValueTask RollbackAsync(OfflinePlayer player, List<(Item Item, byte EquipSlot)> undo)
    {
        foreach (var (item, equipSlot) in undo)
        {
            await MoveAction.MoveItemAsync(player, item.ItemSlot, Storages.Inventory, equipSlot, Storages.Inventory).ConfigureAwait(false);
            if (player.Inventory?.GetItem(equipSlot) != item)
            {
                player.Logger.LogWarning("Bot '{Name}' could not put '{Item}' back on into slot {Slot}.", player.Name, item, equipSlot);
            }
        }
    }

    /// <summary>
    /// Gets what an item is worth without the levels which it gets by Jewels of Bless. The higher ones are too expensive to ignore them.
    /// </summary>
    private static int GetScoreWithoutBless(Item item) => GetScore(item) - (Math.Min(item.Level, HighestBlessLevel) * LevelWorth);

    /// <summary>
    /// Determines whether the bot puts a treasure on right where it found it, even if it has to be upgraded first to be
    /// stronger than what the bot wears. The teammates of a player don't, because they upgrade it at the next visit in town.
    /// </summary>
    private static bool WearsTreasuresAtOnce(Player player)
        => player is OfflinePlayer bot && !BotOutfitter.IsSupported(bot);

    /// <summary>
    /// Determines whether the bot already wears a part of the light set out of which it makes an excellent or ancient one
    /// (see <see cref="BotJewelHandler.GetPartsForTreasures"/>). A single part of another set would only break it.
    /// </summary>
    private static bool KeepsLightSet(Player player, Item? worn)
        => worn?.Definition is { } definition && BotGearPlanner.IsPartOfLightSet(definition) && BotBuild.IsPureSupporter(player);

    /// <summary>
    /// Plans how a bot could wear a treasure, now or after the next visit in town. The treasures drop without any upgrade,
    /// so only the items themselves count, as long as the bot can upgrade it in town before it puts it on: it has
    /// to be able to wear it then, and it has to be worth the jewels (see <see cref="BotUpgradePlanner"/>).
    /// </summary>
    private static EquipSwap? PlanTreasureSwap(OfflinePlayer bot, Item item)
    {
        if (TryPlanSwap(bot, item) is { } plan)
        {
            return plan;
        }

        if (!IsTreasure(item)
            || !GuaranteedSuccessFeaturePlugIn.IsActive(bot)
            || TryPlanSwap(bot, BotJewelHandler.GetHighestCopy(bot, item)) is not { } laterPlan
            || GetBaseScore(item) < laterPlan.Removed.Sum(GetBaseScore) + UpgradeScoreMargin)
        {
            return null;
        }

        var missingScore = Math.Max(0, laterPlan.Removed.Sum(GetScore) + UpgradeScoreMargin - GetScore(item));
        var requiredLevel = item.Level + ((missingScore + LevelWorth - 1) / LevelWorth);
        return BotUpgradePlanner.IsWorthUpgrading(bot, item, requiredLevel) ? laterPlan : null;
    }

    /// <summary>
    /// Gets how well a planned swap suits the bot. The weaker the item which it wears, the more it needs another one.
    /// </summary>
    private static (bool IsStartingClass, int Need) GetSuitability(Player player, EquipSwap plan)
        => (player.SelectedCharacter?.CharacterClass?.LevelRequirementByCreation == 0, -plan.Removed.Sum(GetBaseScore));

    /// <summary>
    /// Plans how the item could be worn: into which slot, and which equipped pieces it would replace.
    /// Returns <c>null</c> when the bot would not (or could not) wear it - which is exactly what makes an
    /// item worth picking up from the ground, so the pickup handler asks the same question through
    /// <see cref="IsUpgradeFor"/>. Beside the piece in the target slot, a two-handed weapon also replaces
    /// whatever blocks the other hand: the engine refuses to equip it otherwise (see
    /// <see cref="ItemExtensions.ConflictsWithEquippedHands"/>), and a bot which does not plan for that
    /// keeps trying (and failing) to put it on forever.
    /// </summary>
    private static EquipSwap? TryPlanSwap(Player player, Item item)
    {
        if (item.Definition is not { } definition
            || player.Inventory is not { } inventory
            || !CanWear(player, item))
        {
            return null;
        }

        if (IsFirstWeapon(inventory, definition))
        {
            // Whatever is in the hands, it's worth less than a weapon. A shield took the place of the bow once,
            // and no bow was good enough to get it back.
            var hand = GetTargetSlots(definition).First();
            return new EquipSwap(hand, GetReplacedItems(inventory, definition, hand));
        }

        EquipSwap? best = null;
        var bestReplacedScore = 0;
        foreach (var slot in GetTargetSlots(definition))
        {
            var equipped = inventory.GetItem(slot);
            if (equipped?.Definition?.IsAmmunition == true)
            {
                // Never displace the ammunition (an archer's arrows) - the bow would stop working.
                continue;
            }

            if (definition.Group == ShieldGroup && equipped?.Definition?.Group <= LastWeaponGroup)
            {
                // The bot fights with a weapon in each hand.
                continue;
            }

            if (KeepsLightSet(player, equipped))
            {
                continue;
            }

            if (equipped is not null && BotJewelryHandler.IsPrecious(equipped) && !BotJewelryHandler.IsPrecious(item))
            {
                // The drop level says little about rings and pendants, their options make the difference.
                continue;
            }

            var removed = new List<Item>(2);
            if (equipped is not null)
            {
                removed.Add(equipped);
            }

            if (definition.ConflictsWithEquippedHands(inventory, slot))
            {
                // Only the main hand resolves such a conflict: taking the two-handed weapon off to fit a
                // shield into the other hand would disarm the bot.
                if (slot != InventoryConstants.LeftHandSlot
                    || inventory.GetItem(InventoryConstants.RightHandSlot) is not { } blocking)
                {
                    continue;
                }

                removed.Add(blocking);
            }

            // What counts is how good both are after the bot used its jewels. Otherwise, it would leave each
            // excellent item on the ground, because its normal gear is upgraded already.
            var candidateScore = GetScore(item) + (removed.Count > 0 ? LevelWorth * GetExpectedLevels(player, item, removed.Max(worn => worn.Level)) : 0);
            var replacedScore = removed.Sum(worn => GetScore(worn) + (LevelWorth * GetExpectedLevels(player, worn, item.Level)));
            if (IsTreasure(item)
                    ? WearsTreasuresAtOnce(player) && removed.All(worn => worn.Level <= HighestReplacedLevel)
                    : removed.Any(IsTreasure))
            {
                candidateScore = GetScoreWithoutBless(item);
                replacedScore = removed.Sum(GetScoreWithoutBless);
            }

            if (removed.Count > 0 && replacedScore + UpgradeScoreMargin > candidateScore)
            {
                continue;
            }

            // Prefer the cheapest swap: an empty slot beats replacing gear, and among occupied slots the
            // weakest gear goes first (this is what spreads rings over both ring slots).
            if (best is null || replacedScore < bestReplacedScore)
            {
                best = new EquipSwap(slot, removed);
                bestReplacedScore = replacedScore;
            }
        }

        return best;
    }

    /// <summary>
    /// Determines whether the bot would get a weapon with the item, while it has none.
    /// </summary>
    private static bool IsFirstWeapon(IStorage inventory, ItemDefinition definition)
        => definition is { Group: <= LastWeaponGroup, IsAmmunition: false }
           && !BotGearPlanner.IsForOtherHand(definition)
           && GetWeapon(inventory) is null;

    /// <summary>
    /// Gets by how many levels the bot can upgrade a treasure, until it has the level of the item which it's compared to.
    /// </summary>
    private static int GetExpectedLevels(Player player, Item item, byte otherLevel)
        => IsTreasure(item) && item.Level < otherLevel
            ? BotJewelHandler.GetReachableLevels(player, item, otherLevel)
            : 0;

    /// <summary>
    /// Gets what has to come off so that the bot can wear the item: the item in the slot, and the one in the other
    /// hand when both can't be held at the same time. A bow and a crossbow need different ammunition, and a hand for it.
    /// </summary>
    private static List<Item> GetReplacedItems(IStorage inventory, ItemDefinition definition, byte slot)
    {
        var replaced = new List<Item>(2);
        if (inventory.GetItem(slot) is { } equipped)
        {
            replaced.Add(equipped);
        }

        if (slot is not (0 or 1))
        {
            return replaced;
        }

        var otherHand = slot == InventoryConstants.LeftHandSlot ? InventoryConstants.RightHandSlot : InventoryConstants.LeftHandSlot;
        if (inventory.GetItem(otherHand) is not { } other)
        {
            return replaced;
        }

        var ammunition = slot == InventoryConstants.RightHandSlot ? ArrowNumber : BoltNumber;
        var isConflict = definition.Group == BowGroup
            ? other.Definition is not { IsAmmunition: true } || other.Definition.Number != ammunition
            : other.Definition is { Group: BowGroup } || definition.ConflictsWithEquippedHands(inventory, slot);
        if (isConflict)
        {
            replaced.Add(other);
        }

        return replaced;
    }

    /// <summary>
    /// The slots the bot considers for this piece: a weapon only goes into the main hand and a shield
    /// only into the off-hand - a bot filling its off-hand with a second (junk) weapon it happens to be
    /// qualified for is neither useful nor a sight any real character offers. Everything else may go into
    /// any of its qualified slots (rings have two).
    /// </summary>
    private static IEnumerable<byte> GetTargetSlots(ItemDefinition definition)
    {
        var slots = definition.ItemSlot!.ItemSlots.Select(s => (byte)s).ToList();
        if (definition.Group <= LastWeaponGroup && slots.Contains(InventoryConstants.LeftHandSlot))
        {
            return [InventoryConstants.LeftHandSlot];
        }

        if (definition.Group == ShieldGroup && slots.Contains(InventoryConstants.RightHandSlot))
        {
            return [InventoryConstants.RightHandSlot];
        }

        return slots;
    }

    /// <summary>
    /// Whether the item is gear this bot would wear at all: an equippable, class-qualified piece which -
    /// if it is a weapon - matches the fighting style of the bot's build (an elf only considers bows, a
    /// caster only staves), so bots don't fill their hands with random qualified junk like a Small Axe.
    /// </summary>
    private static bool IsWearableCandidate(Player player, ItemDefinition definition, CharacterClass characterClass)
    {
        if (definition.ItemSlot is not { ItemSlots.Count: > 0 }
            || definition.IsAmmunition
            || !definition.QualifiedCharacters.Contains(characterClass))
        {
            return false;
        }

        if (definition.Group > LastWeaponGroup)
        {
            return true;
        }

        return BotProgression.IsPreferredWeaponGroup(characterClass, player.SelectedCharacter!.Name, (byte)definition.Group);
    }

    /// <summary>
    /// A planned equip: the slot the candidate goes into, and the equipped pieces which have to come off
    /// for it (the gear in the target slot, plus the other hand's item when a two-handed weapon needs it).
    /// </summary>
    private sealed record EquipSwap(byte Slot, IReadOnlyList<Item> Removed);
}
