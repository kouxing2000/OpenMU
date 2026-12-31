// <copyright file="BotUpgradePlanner.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Decides whether an item is worth the jewels which a bot would have to spend on it. It counts two things, like a
/// player does: what the jewels cost, compared with the money of the bot, and how long it's going to wear the item. Nobody
/// upgrades something from +0 to +13 which gets replaced a few levels later.
/// </summary>
internal static class BotUpgradePlanner
{
    /// <summary>The highest item level which only takes Jewels of Bless. That's cheap, so it's fine for any item which is better.</summary>
    private const byte CheapLevel = 6;

    /// <summary>An item which the bot replaces within that many levels isn't worth more than the <see cref="CheapLevel"/>.</summary>
    private const int ShortestUse = 30;

    /// <summary>
    /// Determines whether it's worth to upgrade an item which the bot found, until it's better than the worn one.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <param name="requiredLevel">The item level at which it's better than the worn one.</param>
    /// <returns><c>true</c>, if the bot can pay for it without its savings, and wears the item for a while.</returns>
    public static bool IsWorthUpgrading(OfflinePlayer bot, Item item, int requiredLevel)
    {
        var bless = Math.Max(0, Math.Min(requiredLevel, CheapLevel) - item.Level);
        var soul = Math.Max(0, requiredLevel - Math.Max(item.Level, CheapLevel));
        var costs = GetCosts(bot, ItemConstants.JewelOfBless, bless) + GetCosts(bot, ItemConstants.JewelOfSoul, soul);
        return (costs == 0 || costs <= bot.Money - BotOutfitter.GetSavings(bot))
               && (soul == 0 || !IsSoonOutgrown(bot, item));
    }

    /// <summary>
    /// Determines whether the bot will soon plan for a weapon or an armor part which is better than this one, even
    /// without counting any upgrade. A better one which it can't buy doesn't count, because nobody knows when it finds one.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if only a few levels are missing for the better one.</returns>
    public static bool IsSoonOutgrown(Player player, Item item)
    {
        var levels = Math.Min(ShortestUse, player.GameContext.Configuration.MaximumLevel - player.Level);
        if (levels <= 0
            || item.Definition is not { } definition
            || !BotGearPlanner.IsPlannedGear(definition, includeShields: false)
            || player.SelectedCharacter?.CharacterClass is not { } characterClass)
        {
            return false;
        }

        var points = BotOutfitter.GetTotalPoints(player, characterClass) + (levels * (long)(player.Attributes?[Stats.PointsPerLevelUp] ?? 0));
        return BotGearPlanner
            .ChooseCandidates(player.GameContext.Configuration, characterClass, player.Name, BotSkillProgressionPlugIn.GetGearRequirementLevel(player) + levels, points)
            .Where(candidate => candidate.Definition != definition && BotOutfitter.GetKind(candidate.Definition) == BotOutfitter.GetKind(definition))
            .Any(candidate => BotEquipmentHandler.GetScore(new TemporaryItem { Definition = candidate.Definition }) > BotEquipmentHandler.GetBaseScore(item)
                              && BotOutfitter.IsSold(player, candidate.Definition));
    }

    /// <summary>
    /// Gets what the jewels cost which the bot doesn't have yet. The teammates of a player get the money for the Jewels of Bless.
    /// </summary>
    private static long GetCosts(OfflinePlayer bot, ItemIdentifier jewel, int count)
    {
        var missing = count - BotJewelHandler.CountInStock(bot, jewel);
        return missing <= 0 || (jewel == ItemConstants.JewelOfBless && BotOutfitter.IsSupported(bot))
            ? 0
            : missing * (BotOutfitter.GetJewelPrice(bot, jewel) ?? int.MaxValue);
    }
}
