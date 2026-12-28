// <copyright file="TeammateFacts.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Globalization;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Quests;

/// <summary>
/// Collects what a teammate knows about itself, the player and their party. The numbers come from the game, so that the
/// language model doesn't have to guess them.
/// </summary>
internal static class TeammateFacts
{
    /// <summary>
    /// The number of characters which fit into the lines of an answer, for a language with an alphabet, and for one like Chinese.
    /// </summary>
    private const int MaximumLetters = 160;

    private const int MaximumIdeographs = 60;

    private static readonly string[] SlotNames =
        ["leftHand", "rightHand", "helm", "armor", "pants", "gloves", "boots", "wings", "pet", "pendant", "ring1", "ring2"];

    private static readonly string[] GestureNames = Enum.GetValues<BotChatGesture>()
        .Where(gesture => gesture != BotChatGesture.None)
        .Select(gesture => gesture.ToString().ToLowerInvariant())
        .ToArray();

    /// <summary>
    /// Describes the current situation of the teammate.
    /// </summary>
    /// <param name="occasion">What just happened.</param>
    /// <param name="teammate">The teammate.</param>
    /// <param name="friend">The player.</param>
    /// <param name="memory">What the teammate has in mind.</param>
    /// <returns>The situation.</returns>
    public static TeammateSituation Describe(TeammateOccasion occasion, OfflinePlayer teammate, Player friend, TeammateRecollection memory)
    {
        var culture = friend.Culture;
        var others = teammate.Party?.PartyList.OfType<Player>().Where(member => member != teammate && member != friend).ToList() ?? [];
        return new TeammateSituation
        {
            Occasion = occasion,
            Me = DescribeFully(teammate, culture),
            Friend = DescribeFully(friend, culture) with { NextClassChangeLevel = ClassChangeAction.GetNextQuest(friend)?.MinimumCharacterLevel },
            Team = others.Select(member => DescribeBriefly(member, culture)).ToList(),
            Map = teammate.CurrentMap?.Definition.Name.GetTranslation(culture),
            Time = DateTime.Now,
            Memory = memory,
            Decisions = TeammateDecisions.GetAll(teammate, others, culture),
            Limits = new TeammateLimits(culture.Name, IsIdeographic(culture) ? MaximumIdeographs : MaximumLetters, GestureNames),
        };
    }

    /// <summary>
    /// Describes an item with its name and its level.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="culture">The culture of the player.</param>
    /// <returns>The description.</returns>
    public static string DescribeItem(Item item, CultureInfo culture)
    {
        var name = BotChatComposer.FormatItem(item.Definition?.Name.GetTranslation(culture), item.Level);
        return item.IsExcellent() || item.IsAncient()
            ? TeammateTexts.Get(item.IsAncient() ? nameof(PlugInResources.AiTeammate_AncientItem) : nameof(PlugInResources.AiTeammate_ExcellentItem), culture, name)
            : name;
    }

    /// <summary>
    /// Gets the name of the class of a character.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="culture">The culture of the player.</param>
    /// <returns>The name.</returns>
    public static string? GetClassName(Player player, CultureInfo culture) => player.SelectedCharacter?.CharacterClass?.Name.GetTranslation(culture);

    private static bool IsIdeographic(CultureInfo culture) => culture.TwoLetterISOLanguageName is "zh" or "ja" or "ko";

    private static TeammateCharacter DescribeBriefly(Player player, CultureInfo culture)
        => new()
        {
            Name = player.Name,
            Class = GetClassName(player, culture),
            Level = (int)(player.Attributes?[Stats.TotalLevel] ?? 0),
        };

    private static TeammateCharacter DescribeFully(Player player, CultureInfo culture)
    {
        var result = DescribeBriefly(player, culture);
        if (player.Attributes is not { } attributes || player.SelectedCharacter is not { CharacterClass: { } characterClass } character)
        {
            return result;
        }

        return result with
        {
            Stats = TeammateDecisions.StatNames
                .Where(stat => characterClass.StatAttributes.Any(attribute => attribute.Attribute == stat.Stat))
                .ToDictionary(stat => TeammateTexts.Get(stat.Name, culture), stat => (int)attributes[stat.Stat]),
            UnspentPoints = character.LevelUpPoints,
            Money = player.Money,
            HealthPercent = (int)(100 * attributes[Attributes.Stats.CurrentHealth] / Math.Max(1, attributes[Attributes.Stats.MaximumHealth])),
            Gear = player.Inventory?.EquippedItems
                .Where(item => item.ItemSlot < SlotNames.Length)
                .DistinctBy(item => item.ItemSlot)
                .OrderBy(item => item.ItemSlot)
                .ToDictionary(item => SlotNames[item.ItemSlot], item => DescribeItem(item, culture)),
        };
    }
}
