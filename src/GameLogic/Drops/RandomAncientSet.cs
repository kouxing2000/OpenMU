// <copyright file="RandomAncientSet.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Drops;

using MUnique.OpenMU.DataModel.Configuration.Items;

/// <summary>
/// Makes items ancient, by assigning them to one of their possible ancient sets.
/// </summary>
internal static class RandomAncientSet
{
    /// <summary>
    /// Tries to assign the item to a random one of its possible ancient sets.
    /// </summary>
    /// <param name="item">The item, which needs to have its definition set.</param>
    /// <param name="randomizer">The randomizer.</param>
    /// <param name="createOptionLink">The function which creates the link to the bonus option. It has to be specified for an item of a persistence context.</param>
    /// <returns><c>true</c>, if the item is ancient now; <c>false</c>, if no ancient set contains such an item.</returns>
    public static bool TryAssign(Item item, IRandomizer randomizer, Func<ItemOptionLink>? createOptionLink = null)
    {
        var ancientSet = item.Definition?.PossibleItemSetGroups
            .Where(DropRules.HasAncientOption)
            .SelectRandom(randomizer);
        if (ancientSet is null)
        {
            return false;
        }

        var itemOfSet = ancientSet.Items.First(i => object.Equals(i.ItemDefinition, item.Definition));
        item.ItemSetGroups.Add(itemOfSet);

        // For example: +5str or +10str.
        if (itemOfSet.BonusOption is { } bonusOption)
        {
            var bonusOptionLink = createOptionLink?.Invoke() ?? new ItemOptionLink();
            bonusOptionLink.ItemOption = bonusOption;
            bonusOptionLink.Level = bonusOption.LevelDependentOptions.Select(o => o.Level).SelectRandom(randomizer);
            item.ItemOptions.Add(bonusOptionLink);
        }

        return true;
    }
}
