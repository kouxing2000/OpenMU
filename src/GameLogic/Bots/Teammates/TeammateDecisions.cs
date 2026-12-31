// <copyright file="TeammateDecisions.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Globalization;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// The decisions of a teammate about itself: what otherwise follows from its name (see <see cref="BotStyle"/>), the player
/// can talk it into. The rest stays the job of the bot.
/// </summary>
internal static class TeammateDecisions
{
    private const string Build = "build";
    private const string Weapons = "weapons";
    private const string Outfit = "outfit";
    private const string ArmorSet = "armor_set";
    private const string Jewelry = "jewelry";

    private const string TwoWeaponsId = "two_weapons";
    private const string ShieldId = "shield";

    /// <summary>
    /// The number of armor sets which are offered.
    /// </summary>
    private const int MaximumSets = 8;

    /// <summary>
    /// Gets the names of the stats for which a character can spend its points.
    /// </summary>
    public static IReadOnlyList<(AttributeDefinition Stat, string Name)> StatNames { get; } =
    [
        (Stats.BaseStrength, nameof(PlugInResources.AiTeammate_Strength)),
        (Stats.BaseAgility, nameof(PlugInResources.AiTeammate_Agility)),
        (Stats.BaseVitality, nameof(PlugInResources.AiTeammate_Vitality)),
        (Stats.BaseEnergy, nameof(PlugInResources.AiTeammate_Energy)),
        (Stats.BaseLeadership, nameof(PlugInResources.AiTeammate_Command)),
    ];

    /// <summary>
    /// Gets all decisions with their options. A decision between less than two options is left out.
    /// </summary>
    /// <param name="teammate">The teammate.</param>
    /// <param name="others">The other members of the party, without the player.</param>
    /// <param name="culture">The culture of the player.</param>
    /// <returns>The decisions.</returns>
    public static IReadOnlyList<TeammateDecision> GetAll(OfflinePlayer teammate, IReadOnlyCollection<Player> others, CultureInfo culture)
    {
        if (teammate.SelectedCharacter is not { CharacterClass: { } characterClass, Name: { } name })
        {
            return [];
        }

        var configuration = teammate.GameContext.Configuration;
        return new[]
            {
                GetBuild(teammate, others, characterClass, name, culture),
                GetWeapons(characterClass, name, culture),
                GetOutfit(characterClass, name, culture),
                GetArmorSet(teammate, configuration, characterClass, name, culture),
                GetJewelry(configuration, name),
            }
            .OfType<TeammateDecision>()
            .Where(decision => decision.Options.Count > 1)
            .Select(decision => decision with { Title = TeammateTexts.Get(decision.Title, culture) })
            .ToList();
    }

    /// <summary>
    /// Changes the choices of a bot by the answer of its brain.
    /// </summary>
    /// <param name="choices">The current choices.</param>
    /// <param name="decision">The decision.</param>
    /// <param name="optionId">The chosen option.</param>
    /// <returns>The new choices; <c>null</c>, if the option doesn't exist or isn't new.</returns>
    public static BotChoices? Decide(BotChoices choices, TeammateDecision decision, string optionId)
    {
        if (decision.Current == optionId || decision.Options.All(option => option.Id != optionId))
        {
            return null;
        }

        switch (decision.Name)
        {
            case Build:
                var numbers = optionId.Split('-').Select(number => int.Parse(number, CultureInfo.InvariantCulture)).ToArray();
                return choices with { BuildKind = numbers[0], Build = numbers[1] };
            case Weapons:
                return choices with { TwoWeapons = optionId == TwoWeaponsId };
            case Outfit:
                var style = Enum.Parse<BotOutfitStyle>(optionId, true);
                return choices with { Outfit = style, FavoriteSet = style == BotOutfitStyle.Practical ? null : choices.FavoriteSet };
            case ArmorSet:
                return choices with { Outfit = BotOutfitStyle.Set, FavoriteSet = short.Parse(optionId, CultureInfo.InvariantCulture) };
            case Jewelry:
                return choices with { JewelryAttribute = Guid.Parse(optionId) };
            default:
                return null;
        }
    }

    private static TeammateDecision GetBuild(OfflinePlayer teammate, IReadOnlyCollection<Player> others, CharacterClass characterClass, string name, CultureInfo culture)
    {
        var options = from kind in Enumerable.Range(0, 2)
                      from build in BotProgression.GetBuilds(characterClass, kind).Select((stats, index) => (Stats: stats, Index: index))
                      select new TeammateOption(GetBuildId(kind, build.Index), DescribeBuild(characterClass, kind, build.Stats, culture));
        var currentKind = BotBuild.GetVariant(name);
        var isOnlySupporter = BotBuild.IsSupportElf(teammate) && !others.Any(BotBuild.IsSupportElf);
        var note = TeammateTexts.Get(nameof(PlugInResources.AiTeammate_BuildNote), culture)
                   + (isOnlySupporter ? " " + TeammateTexts.Get(nameof(PlugInResources.AiTeammate_OnlySupporterNote), culture) : string.Empty);
        return new TeammateDecision(
            Build,
            nameof(PlugInResources.AiTeammate_BuildDecision),
            GetBuildId(currentKind, BotStyle.GetBuildIndex(name, BotProgression.GetBuilds(characterClass, currentKind).Length)),
            options.ToList(),
            note);
    }

    private static string GetBuildId(int kind, int index) => string.Create(CultureInfo.InvariantCulture, $"{kind}-{index}");

    private static string DescribeBuild(CharacterClass characterClass, int kind, IEnumerable<(AttributeDefinition Stat, int Weight)> build, CultureInfo culture)
    {
        var text = string.Join(", ", build.Select(share => $"{TeammateTexts.Get(StatNames.First(stat => stat.Stat == share.Stat).Name, culture)} {share.Weight}%"));
        return BotBuild.IsElf(characterClass) && kind == BotBuild.WantedVariant(true)
            ? TeammateTexts.Get(nameof(PlugInResources.AiTeammate_SupporterBuild), culture, text)
            : text;
    }

    private static TeammateDecision? GetWeapons(CharacterClass characterClass, string name, CultureInfo culture)
        => BotBuild.GetLine(characterClass) is BotClassNumbers.DarkKnightNumber or BotClassNumbers.MagicGladiatorNumber
           && BotProgression.IsPreferredWeaponGroup(characterClass, name, 0)
            ? new TeammateDecision(
                Weapons,
                nameof(PlugInResources.AiTeammate_WeaponsDecision),
                BotStyle.PrefersTwoWeapons(characterClass, name) ? TwoWeaponsId : ShieldId,
                [
                    new(TwoWeaponsId, TeammateTexts.Get(nameof(PlugInResources.AiTeammate_TwoWeapons), culture)),
                    new(ShieldId, TeammateTexts.Get(nameof(PlugInResources.AiTeammate_Shield), culture)),
                ],
                TeammateTexts.Get(nameof(PlugInResources.AiTeammate_GearNote), culture))
            : null;

    private static TeammateDecision GetOutfit(CharacterClass characterClass, string name, CultureInfo culture)
        => new(
            Outfit,
            nameof(PlugInResources.AiTeammate_OutfitDecision),
            GetOutfitId(BotStyle.GetOutfitStyle(characterClass, name)),
            [
                new(GetOutfitId(BotOutfitStyle.Set), TeammateTexts.Get(nameof(PlugInResources.AiTeammate_SetOutfit), culture)),
                new(GetOutfitId(BotOutfitStyle.Mixed), TeammateTexts.Get(nameof(PlugInResources.AiTeammate_MixedOutfit), culture)),
                new(GetOutfitId(BotOutfitStyle.Practical), TeammateTexts.Get(nameof(PlugInResources.AiTeammate_PracticalOutfit), culture)),
            ],
            TeammateTexts.Get(nameof(PlugInResources.AiTeammate_GearNote), culture));

    private static string GetOutfitId(BotOutfitStyle style) => style.ToString().ToLowerInvariant();

    private static TeammateDecision GetArmorSet(OfflinePlayer teammate, GameConfiguration configuration, CharacterClass characterClass, string name, CultureInfo culture)
        => new(
            ArmorSet,
            nameof(PlugInResources.AiTeammate_ArmorSetDecision),
            BotChoices.Get(name).FavoriteSet?.ToString(CultureInfo.InvariantCulture),
            BotGearPlanner.GetChoosableSets(configuration, characterClass, name, BotSkillProgressionPlugIn.GetGearRequirementLevel(teammate))
                .Take(MaximumSets)
                .Select(part => new TeammateOption(
                    part.Number.ToString(CultureInfo.InvariantCulture),
                    TeammateTexts.Get(
                        BotOutfitter.CanWearSet(teammate, part) ? nameof(PlugInResources.AiTeammate_WearableSet) : nameof(PlugInResources.AiTeammate_LaterSet),
                        culture,
                        GetSetName(configuration, characterClass, part, culture))))
                .ToList(),
            TeammateTexts.Get(nameof(PlugInResources.AiTeammate_GearNote), culture));

    /// <summary>
    /// Gets the name of an armor set, which is what the names of its parts have in common.
    /// </summary>
    private static string GetSetName(GameConfiguration configuration, CharacterClass characterClass, ItemDefinition part, CultureInfo culture)
    {
        var partName = part.Name.GetTranslation(culture) ?? string.Empty;
        var names = configuration.Items
            .Where(item => item.Number == part.Number && BotGearPlanner.IsArmor(item) && item.QualifiedCharacters.Contains(characterClass))
            .Select(item => item.Name.GetTranslation(culture) ?? string.Empty)
            .ToList();
        var length = 0;
        while (length < partName.Length && names.All(name => name.Length > length && name[length] == partName[length]))
        {
            length++;
        }

        var setName = partName[..length].TrimEnd(' ', '-', '之', '的');
        return setName.Length > 1 ? setName : partName;
    }

    private static TeammateDecision GetJewelry(GameConfiguration configuration, string name)
        => new(
            Jewelry,
            nameof(PlugInResources.AiTeammate_JewelryDecision),
            BotChoices.Get(name).JewelryAttribute?.ToString(),
            BotJewelryHandler.GetChoosableOptions(configuration)
                .Select(option => option.PowerUpDefinition!.TargetAttribute!)
                .Select(attribute => new TeammateOption(attribute.Id.ToString(), attribute.Designation ?? string.Empty))
                .ToList());
}
