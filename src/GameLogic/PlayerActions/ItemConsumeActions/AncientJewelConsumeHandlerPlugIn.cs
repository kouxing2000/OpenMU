// -----------------------------------------------------------------------
// <copyright file="AncientJewelConsumeHandlerPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Drops;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Consume handler for the Jewel of Ancients, which makes a normal item ancient: it becomes a part of a random one of its possible ancient sets.
/// The original game doesn't have this jewel.
/// </summary>
[Guid("5B0E7C94-6A1D-4F38-8E25-93C4D1A7F06B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AncientJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.AncientJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AncientJewelConsumeHandlerPlugIn : ItemModifyConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.JewelOfAncients;

    /// <inheritdoc/>
    protected override bool ModifyItem(Item item, IContext persistenceContext, bool isSuccessGuaranteed)
    {
        // Ancient items are never excellent, and don't have sockets.
        if (!item.IsWearable() || item.IsExcellent() || item.IsAncient() || item.SocketCount > 0
            || !RandomAncientSet.TryAssign(item, Rand.GetRandomizer(), () => persistenceContext.CreateNew<ItemOptionLink>()))
        {
            return false;
        }

        // Every ancient item has its skill, like the ones which are dropped.
        item.HasSkill |= item.CanHaveSkill();
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return true;
    }
}
