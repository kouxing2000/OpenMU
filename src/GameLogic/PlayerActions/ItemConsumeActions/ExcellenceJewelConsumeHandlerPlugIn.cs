// -----------------------------------------------------------------------
// <copyright file="ExcellenceJewelConsumeHandlerPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Consume handler for the Jewel of Elevation, which makes a normal item excellent: it gets one to three random excellent options.
/// In the original game this jewel only works on the lucky items, for which there is no handler.
/// </summary>
[Guid("D4B86E13-5F07-4A2C-9C31-E27A60F9B58D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ExcellenceJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ExcellenceJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ExcellenceJewelConsumeHandlerPlugIn : ItemModifyConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.JewelOfElevation;

    /// <inheritdoc/>
    protected override bool ModifyItem(Item item, IContext persistenceContext, bool isSuccessGuaranteed)
    {
        // Ancient items and items with sockets are never excellent.
        if (!item.IsWearable() || item.IsExcellent() || item.IsAncient() || item.SocketCount > 0)
        {
            return false;
        }

        var options = RandomExcellentOptions.Select(RandomExcellentOptions.GetPossibleOptions(item));
        if (options.Count == 0)
        {
            return false;
        }

        foreach (var option in options)
        {
            var link = persistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = option;
            item.ItemOptions.Add(link);
        }

        // Every excellent item has its skill, like the ones which are dropped.
        item.HasSkill |= item.CanHaveSkill();
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return true;
    }
}
