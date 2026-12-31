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
    /// <param name="characterClasses">The character classes for which the set should be. Without them, every set of the item is possible.</param>
    /// <param name="isAllowed">The condition for the ancient sets. Without it, every set of the item is possible.</param>
    /// <returns><c>true</c>, if the item is ancient now; <c>false</c>, if no allowed ancient set contains such an item.</returns>
    public static bool TryAssign(Item item, IRandomizer randomizer, Func<ItemOptionLink>? createOptionLink = null, ICollection<CharacterClass>? characterClasses = null, Func<ItemSetGroup, bool>? isAllowed = null)
    {
        var ancientSets = item.Definition?.PossibleItemSetGroups.Where(set => DropRules.HasAncientOption(set) && isAllowed?.Invoke(set) is not false) ?? [];
        if (characterClasses is { Count: > 0 })
        {
            // Everyone can wear the rings and pendants, but not the armor of the same set. Some classes can wear no complete
            // set, because there are no helms or gloves for them, so the sets with the fewest missing parts are taken.
            ancientSets = ancientSets
                .GroupBy(set => set.Items.Count(part => part.ItemDefinition?.QualifiedCharacters.Any(characterClasses.Contains) is not true))
                .MinBy(sets => sets.Key) ?? ancientSets;
        }

        var ancientSet = ancientSets.SelectRandom(randomizer);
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
