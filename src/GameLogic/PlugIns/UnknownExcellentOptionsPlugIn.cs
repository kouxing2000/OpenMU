// <copyright file="UnknownExcellentOptionsPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Merchants don't tell which excellent options their excellent items have. The player gets random ones when it buys
/// the item, with the same chances as with a jewel. The options of the offered item only determine its price.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UnknownExcellentOptionsPlugIn_Name), Description = nameof(PlugInResources.UnknownExcellentOptionsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B0A5C1F3-52D9-4C86-9A3E-6F1B7D2E8C40")]
public class UnknownExcellentOptionsPlugIn : INpcItemPurchasePlugIn
{
    /// <inheritdoc />
    public ValueTask BeforePurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs)
    {
        if (eventArgs is { Cancel: false, ReplacementItem: null } && eventArgs.StoreItem.IsExcellent())
        {
            eventArgs.ReplacementItem = CreateItemWithRandomOptions(eventArgs.StoreItem);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask AfterPurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs, Item boughtItem) => ValueTask.CompletedTask;

    private static Item CreateItemWithRandomOptions(Item storeItem)
    {
        var item = new TemporaryItem();
        item.AssignValues(storeItem);
        foreach (var link in item.ItemOptions.Where(link => link.ItemOption?.OptionType == ItemOptionTypes.Excellent).ToList())
        {
            item.ItemOptions.Remove(link);
        }

        foreach (var option in RandomExcellentOptions.Select(RandomExcellentOptions.GetPossibleOptions(item)))
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = option });
        }

        return item;
    }
}
