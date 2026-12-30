// <copyright file="GameMasterItemFactoryTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.Administration;
using MUnique.OpenMU.GameServer.RemoteView;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Persistence.InMemory;

/// <summary>
/// Tests the items which a game master creates.
/// </summary>
[TestFixture]
public class GameMasterItemFactoryTest
{
    /// <summary>
    /// Tests that a piece of an ancient set only gets a bonus option if the set has one. A link without an option would
    /// throw exceptions as soon as somebody wears the item, and the character couldn't enter the game anymore.
    /// </summary>
    /// <param name="hasBonus">If set to <c>true</c>, the set has a bonus option.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void AncientItem(bool hasBonus)
    {
        var (definition, itemOfSet) = CreateAncientItem(hasBonus);

        var item = GameMasterItemFactory.CreateItem(definition, new ItemSpecification(0, 1, AncientSet: 1));

        Assert.That(item.ItemSetGroups, Is.EqualTo(new[] { itemOfSet }));
        Assert.That(item.ItemOptions.Select(link => link.ItemOption), Is.EqualTo(GetExpectedOptions(itemOfSet)));
    }

    /// <summary>
    /// Tests the same for an item which is read from its serialized form.
    /// </summary>
    /// <param name="hasBonus">If set to <c>true</c>, the set has a bonus option.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void DeserializedAncientItem(bool hasBonus)
    {
        var (definition, itemOfSet) = CreateAncientItem(hasBonus);
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var item = context.CreateNew<Item>();
        item.Definition = definition;

        ItemSerializerHelper.AddAncientOption(1, 2, context, item);

        Assert.That(item.ItemSetGroups, Is.EqualTo(new[] { itemOfSet }));
        Assert.That(item.ItemOptions.Select(link => link.ItemOption), Is.EqualTo(GetExpectedOptions(itemOfSet)));
    }

    private static IEnumerable<IncreasableItemOption> GetExpectedOptions(ItemOfItemSet itemOfSet)
        => itemOfSet.BonusOption is { } bonusOption ? [bonusOption] : [];

    private static (ItemDefinition Definition, ItemOfItemSet ItemOfSet) CreateAncientItem(bool hasBonus)
    {
        var definition = new Persistence.BasicModel.ItemDefinition { Number = 1, Width = 1, Height = 1, Durability = 20 };
        var itemOfSet = new Persistence.BasicModel.ItemOfItemSet
        {
            AncientSetDiscriminator = 1,
            ItemDefinition = definition,
            BonusOption = hasBonus ? new Persistence.BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.AncientBonus } : null,
        };
        var options = new Persistence.BasicModel.ItemOptionDefinition();
        options.PossibleOptions.Add(new Persistence.BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.AncientOption });
        var set = new Persistence.BasicModel.ItemSetGroup { Options = options };
        set.Items.Add(itemOfSet);
        definition.PossibleItemSetGroups.Add(set);
        return (definition, itemOfSet);
    }
}
