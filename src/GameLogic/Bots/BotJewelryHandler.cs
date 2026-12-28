// <copyright file="BotJewelryHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Gives a bot an excellent pendant and two excellent rings (see <see cref="BotConfiguration.ExcellentJewelry"/>)
/// as soon as it may wear them. Which ones, and which options they have, follows from the name of the bot (see
/// <see cref="BotStyle"/>), so that hardly any bot wears the same as another one. Like wings, they are put straight
/// into their slot, and what the bot wore there is destroyed.
/// </summary>
internal static class BotJewelryHandler
{
    /// <summary>The item group of the pendants and rings. It includes the pets, too.</summary>
    internal const byte JewelryGroup = 13;

    /// <summary>The highest number of excellent options per piece.</summary>
    private const int MaximumExcellentOptions = 2;

    /// <summary>The item levels, the highest one which the bot may wear is taken.</summary>
    private static readonly byte[] ItemLevels = [3, 2, 1, 0];

    private static readonly byte[] Slots = [InventoryConstants.PendantSlot, InventoryConstants.Ring1Slot, InventoryConstants.Ring2Slot];

    /// <summary>
    /// Puts on the jewelry which the bot is missing. It has to run inside the tick of the bot, like everything
    /// which changes its inventory (see <see cref="OfflinePlayer.PendingBotActions"/>).
    /// </summary>
    /// <param name="bot">The bot.</param>
    public static async ValueTask WearExcellentJewelryAsync(OfflinePlayer bot)
    {
        if (BotFeaturePlugIn.GetConfiguration(bot.GameContext) is not { ExcellentJewelry: true }
            || bot.Inventory is not { } inventory)
        {
            return;
        }

        foreach (var slot in Slots)
        {
            if (PlanNext(bot, slot) is not { } plan)
            {
                continue;
            }

            if (inventory.GetItem(slot) is { } replaced)
            {
                await bot.DestroyInventoryItemAsync(replaced).ConfigureAwait(false);
            }

            var item = bot.PersistenceContext.CreateNew<Item>();
            item.AssignValues(plan);
            if (await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
            {
                bot.Logger.LogDebug("Bot '{Name}' got '{Item}'.", bot.Name, item);
            }
            else
            {
                await bot.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                bot.Logger.LogWarning("Bot '{Name}' could not put on '{Item}'.", bot.Name, item);
            }
        }
    }

    /// <summary>
    /// Determines whether the item is a pendant or ring which a bot never takes off for a normal one.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it's excellent or ancient.</returns>
    public static bool IsPrecious(Item item)
        => item.Definition?.Group == JewelryGroup && (item.IsExcellent() || item.IsAncient());

    /// <summary>
    /// Decides what the bot should wear in the slot.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="slot">The slot of the pendant or of a ring.</param>
    /// <returns>The item; <c>null</c>, if the bot already wears an excellent or ancient one, or may not wear any yet.</returns>
    internal static Item? PlanNext(Player bot, byte slot)
    {
        if (bot.Inventory is not { } inventory
            || bot.Attributes is not { } attributes
            || bot.SelectedCharacter?.CharacterClass is not { } characterClass)
        {
            return null;
        }

        var wantedAttribute = BotChoices.Get(bot.Name).JewelryAttribute;
        if (inventory.GetItem(slot) is { } worn
            && IsPrecious(worn)
            && (worn.IsAncient() || wantedAttribute is null || worn.ItemOptions.Any(link => Increases(link.ItemOption, wantedAttribute))))
        {
            return null;
        }

        // An elf shoots arrows, no matter how much energy it has for its buffs.
        var isCaster = !BotBuild.IsElf(characterClass) && attributes[Stats.TotalEnergy] > attributes[Stats.TotalStrength];
        var otherSlot = slot == InventoryConstants.Ring1Slot ? InventoryConstants.Ring2Slot : InventoryConstants.Ring1Slot;
        var otherRing = inventory.GetItem(otherSlot)?.Definition;
        var definitions = GetDefinitions(bot.GameContext.Configuration, slot);
        if (inventory.GetItem(slot) is { } replaced && IsPrecious(replaced))
        {
            // It only takes off a precious one for the option which it decided for. A pendant doesn't have the options of a ring.
            definitions = definitions.Where(definition => GetExcellentOptions(definition).Any(option => Increases(option, wantedAttribute)));
        }

        return definitions
            .OrderByDescending(definition => FitsFightingStyle(definition, isCaster))
            .ThenBy(definition => definition == otherRing)
            .ThenBy(definition => BotStyle.GetJewelryTaste(bot.Name, slot, (uint)definition.Number))
            .Select(definition => CreateWearable(bot, definition, slot))
            .FirstOrDefault(item => item is not null);
    }

    /// <summary>
    /// Gets the options for which a bot can decide: all excellent options of the pendants and rings of the game.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <returns>One option per attribute.</returns>
    internal static IEnumerable<IncreasableItemOption> GetChoosableOptions(GameConfiguration configuration)
        => Slots
            .SelectMany(slot => GetDefinitions(configuration, slot))
            .Distinct()
            .SelectMany(GetExcellentOptions)
            .Where(option => option.PowerUpDefinition?.TargetAttribute is not null)
            .DistinctBy(option => option.PowerUpDefinition!.TargetAttribute!.Id);

    private static IEnumerable<ItemDefinition> GetDefinitions(GameConfiguration configuration, byte slot)
        => configuration.Items
            .Where(definition => definition.Group == JewelryGroup
                                 && definition.ItemSlot?.ItemSlots.Contains(slot) == true
                                 && GetExcellentOptions(definition).Any());

    private static bool Increases(IncreasableItemOption? option, Guid? attributeId)
        => attributeId is not null && option?.PowerUpDefinition?.TargetAttribute?.Id == attributeId;

    private static IEnumerable<IncreasableItemOption> GetExcellentOptions(ItemDefinition definition)
        => definition.PossibleItemOptions
            .SelectMany(options => options.PossibleOptions)
            .Where(option => option.OptionType == ItemOptionTypes.Excellent);

    /// <summary>
    /// The options of a pendant increase either the physical damage or the wizardry. A ring fits everybody.
    /// </summary>
    private static bool FitsFightingStyle(ItemDefinition definition, bool isCaster)
    {
        var unwanted = isCaster ? Stats.PhysicalBaseDmg : Stats.WizardryBaseDmg;
        return GetExcellentOptions(definition).All(option => option.PowerUpDefinition?.TargetAttribute != unwanted);
    }

    private static Item? CreateWearable(Player bot, ItemDefinition definition, byte slot)
    {
        var item = new TemporaryItem { Definition = definition, Durability = definition.Durability };
        foreach (var level in ItemLevels.Where(level => level <= definition.MaximumItemLevel))
        {
            item.Level = level;
            if (BotEquipmentHandler.CanWear(bot, item))
            {
                AddOptions(item, bot.Name, slot);
                return item;
            }
        }

        return null;
    }

    private static void AddOptions(Item item, string characterName, byte slot)
    {
        uint GetTaste(IncreasableItemOption option) => BotStyle.GetJewelryTaste(characterName, slot, 0x100u + (uint)option.Number);

        var count = 1 + (int)(BotStyle.GetJewelryTaste(characterName, slot, 0x200u) % MaximumExcellentOptions);
        var wantedAttribute = BotChoices.Get(characterName).JewelryAttribute;
        foreach (var option in GetExcellentOptions(item.Definition!).OrderByDescending(option => Increases(option, wantedAttribute)).ThenByDescending(BotMerchandise.IsWanted).ThenBy(GetTaste).Take(count))
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = option });
        }

        var additionalOption = item.Definition!.PossibleItemOptions
            .SelectMany(options => options.PossibleOptions)
            .FirstOrDefault(option => option.OptionType == ItemOptionTypes.Option);
        if (additionalOption?.LevelDependentOptions.Count is > 0 and var levels)
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = additionalOption, Level = 1 + (int)(BotStyle.GetJewelryTaste(characterName, slot, 0x300u) % levels) });
        }
    }
}
