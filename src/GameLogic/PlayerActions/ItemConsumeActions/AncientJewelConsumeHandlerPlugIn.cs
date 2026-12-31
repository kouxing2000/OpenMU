// -----------------------------------------------------------------------
// <copyright file="AncientJewelConsumeHandlerPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Drops;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Consume handler for the Jewel of Ancients, which makes a normal item ancient: it becomes a part of a random one of its possible ancient sets.
/// An item which is ancient already changes to another one of its possible sets, if there is one.
/// The original game doesn't have this jewel.
/// </summary>
[Guid("5B0E7C94-6A1D-4F38-8E25-93C4D1A7F06B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AncientJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.AncientJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AncientJewelConsumeHandlerPlugIn : ItemModifyConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.JewelOfAncients;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        var previousLinks = targetItem is null ? [] : GetBonusLinks(targetItem);
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        foreach (var removedLink in previousLinks)
        {
            await player.PersistenceContext.DeleteAsync(removedLink).ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc/>
    protected override bool ModifyItem(Item item, IContext persistenceContext, bool isSuccessGuaranteed)
    {
        // Ancient items are never excellent, and don't have sockets.
        var previousParts = item.ItemSetGroups.Where(part => part.AncientSetDiscriminator > 0).ToList();
        var previousLinks = GetBonusLinks(item);
        if (!item.IsWearable() || item.IsExcellent() || item.SocketCount > 0
            || !RandomAncientSet.TryAssign(
                item,
                Rand.GetRandomizer(),
                () => persistenceContext.CreateNew<ItemOptionLink>(),
                isAllowed: set => !set.Items.Any(previousParts.Contains)))
        {
            return false;
        }

        foreach (var part in previousParts)
        {
            item.ItemSetGroups.Remove(part);
        }

        foreach (var link in previousLinks)
        {
            item.ItemOptions.Remove(link);
        }

        // Every ancient item has its skill, like the ones which are dropped.
        item.HasSkill |= item.CanHaveSkill();
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return true;
    }

    private static List<ItemOptionLink> GetBonusLinks(Item item)
    {
        return item.ItemOptions.Where(link => link.ItemOption?.OptionType == ItemOptionTypes.AncientBonus).ToList();
    }
}
