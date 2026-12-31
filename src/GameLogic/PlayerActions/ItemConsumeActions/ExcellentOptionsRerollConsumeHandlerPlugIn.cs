// -----------------------------------------------------------------------
// <copyright file="ExcellentOptionsRerollConsumeHandlerPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Consume handler for the Jewel of Extension, which replaces the excellent options of an excellent item by one to three random ones, and those of a ring or a pendant by three to six.
/// On a part of an ancient set, it raises the bonus which this part has on its own to its highest level. That's not left to chance,
/// because there are only two levels, and what else a set gives is always the same.
/// In the original game this jewel only repairs the lucky items, for which there is no handler.
/// </summary>
[Guid("7B1F0C62-93D4-4E8A-A6B5-0D2C58E4F719")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ExcellentOptionsRerollConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ExcellentOptionsRerollConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ExcellentOptionsRerollConsumeHandlerPlugIn : ItemModifyConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.JewelOfExtension;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        var previousLinks = targetItem is null ? [] : GetExcellentLinks(targetItem);
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        foreach (var removedLink in previousLinks.Except(targetItem!.ItemOptions))
        {
            await player.PersistenceContext.DeleteAsync(removedLink).ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc/>
    protected override bool ModifyItem(Item item, IContext persistenceContext, bool isSuccessGuaranteed)
    {
        var links = GetExcellentLinks(item);
        if (item.IsWearable() && links.Count == 0)
        {
            return TryRaiseAncientBonus(item);
        }

        var possibleOptions = RandomExcellentOptions.GetPossibleOptions(item);
        if (!item.IsWearable() || links.Count == 0 || possibleOptions.Count == 0)
        {
            return false;
        }

        // The jewel should never be wasted by getting the same options again.
        var newOptions = RandomExcellentOptions.Select(item);
        while (possibleOptions.Count > RandomExcellentOptions.GetMinimumCount(item) && newOptions.ToHashSet().SetEquals(links.Select(link => link.ItemOption!)))
        {
            newOptions = RandomExcellentOptions.Select(item);
        }

        foreach (var link in links.Skip(newOptions.Count))
        {
            item.ItemOptions.Remove(link);
        }

        for (var i = 0; i < newOptions.Count; i++)
        {
            if (i < links.Count)
            {
                links[i].ItemOption = newOptions[i];
                continue;
            }

            var newLink = persistenceContext.CreateNew<ItemOptionLink>();
            newLink.ItemOption = newOptions[i];
            item.ItemOptions.Add(newLink);
        }

        item.Durability = Math.Min(item.Durability, item.GetMaximumDurabilityOfOnePiece());
        return true;
    }

    private static bool TryRaiseAncientBonus(Item item)
    {
        if (item.ItemOptions.FirstOrDefault(link => link.ItemOption?.OptionType == ItemOptionTypes.AncientBonus) is not { } bonus)
        {
            return false;
        }

        var highestLevel = bonus.ItemOption!.LevelDependentOptions.Select(option => option.Level).DefaultIfEmpty(0).Max();
        if (bonus.Level >= highestLevel)
        {
            return false;
        }

        bonus.Level = highestLevel;
        return true;
    }

    private static List<ItemOptionLink> GetExcellentLinks(Item item)
    {
        return item.ItemOptions.Where(link => link.ItemOption?.OptionType == ItemOptionTypes.Excellent).ToList();
    }
}
