// <copyright file="BotGearPlanner.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Drops;

/// <summary>
/// Plans how many stat points a bot keeps for the requirements of its gear, so the weighted split of
/// <see cref="BotProgression.SplitPoints"/> can't leave it unable to wear its armor, shield or weapon.
/// </summary>
/// <remarks>
/// Two kinds of gear count, both by the same requirement calculation the game applies to players
/// (<see cref="ItemExtensions.GetRequirements"/>, which grows with the item level and the options):
/// <list type="bullet">
///   <item><description>
///     The pieces the bot wears, one item level above their current one. The bot takes a piece off to
///     apply a jewel and has to be able to put it back on, also after the upgrade succeeded; a piece it
///     can't wear anymore ends up sold as junk. These are always kept.
///   </description></item>
///   <item><description>
///     The best weapon (of the build's fighting style) and armor pieces the bot can find at its level:
///     monster drops whose drop level and level requirement don't exceed the character level, counted as
///     the merchants sell them, or else as dropped (+0, no options) - event rewards like the Archangel weapons are not found while hunting.
///     A candidate which would raise the cost of all planned gear beyond
///     <see cref="CandidateBudgetPercent"/> % of the bot's points (counting what the requirements take
///     beyond the build's own investment) is skipped - otherwise the top set of a class (e.g. the Titan
///     Armor's 899 strength at level 150) would swallow the whole build of a character which can't reach
///     it yet anyway. Of the affordable ones, a practical bot plans for the cheapest for its build among those
///     close to the best drop level (see <see cref="DropLevelSlack"/>). The others have a wider choice, and
///     decide by their personal style (see <see cref="BotStyle"/>): most of them for all parts of a single set.
///   </description></item>
/// </list>
/// Shields only count while worn: a bow or a two-handed staff leaves no hand for one, so planning for the
/// best shield would put points aside which many builds never use.
/// Weapons don't count for a healer (see <see cref="BotBuild.IsSupportElf(CharacterClass?, string?)"/>): its blessings grow with
/// its energy, and it hardly hits anything. It takes the best bow which it can hold anyway, and spends little on its
/// taste. Otherwise, some healers put twice as many points into the agility for their bow as into energy.
/// Those who spend nearly everything for energy (see <see cref="BotBuild.IsPureSupporter(CharacterClass?, string?)"/>)
/// only choose between the light sets, because the better ones would cost them hundreds of points. They make excellent
/// or ancient items out of theirs (see <see cref="GetTreasureCopy"/>), which require more than what the merchants sell, so
/// that's what they plan for as soon as they have the points.
/// Wings, pets and jewelry are not part of it: they require only a character level, never a stat (a
/// Dark Lord's pets need leadership, which its build invests anyway).
/// </remarks>
internal static class BotGearPlanner
{
    /// <summary>The highest item group which is a weapon (0 sword, 1 axe, 2 mace, 3 spear, 4 bow, 5 staff).</summary>
    internal const byte LastWeaponGroup = 5;

    /// <summary>The item group of the shields.</summary>
    internal const byte ShieldGroup = 6;

    /// <summary>
    /// The highest share of all a bot's points a candidate's requirements may take beyond what the build
    /// invests into the stats anyway. Half keeps the build recognizable while still letting e.g. a
    /// supporter elf put the agility of a good armor set aside.
    /// </summary>
    private const int CandidateBudgetPercent = 50;

    /// <summary>
    /// The highest share of all a bot's points which it spends additionally on what it likes, instead of the
    /// best for its build. If there is nothing it can afford with it, only the <see cref="CandidateBudgetPercent"/> count.
    /// </summary>
    private const int TasteBudgetPercent = 25;

    /// <summary>
    /// The same as <see cref="TasteBudgetPercent"/> for a healer, which needs its points for energy.
    /// </summary>
    private const int HealerTasteBudgetPercent = 5;

    /// <summary>The number of the Wind set, the first one which a pure supporter wants to keep.</summary>
    private const short WindSetNumber = 12;

    /// <summary>The item level up to which a Jewel of Bless upgrades. A pure supporter plans for an excellent or ancient set of this level.</summary>
    private const byte PlannedItemLevel = 6;

    /// <summary>
    /// How many drop levels below the best affordable candidate a cheaper one still counts as just as
    /// good. The sets of a class lie close together in drop level but are cut for different builds (a
    /// Magic Gladiator's strength set next to its energy set), and picking by drop level alone planned
    /// the strength set for the energy build.
    /// </summary>
    private const int DropLevelSlack = 20;

    /// <summary>The item groups of the armor pieces: 7 helm, 8 armor, 9 pants, 10 gloves, 11 boots.</summary>
    private static readonly byte[] ArmorGroups = [7, 8, 9, 10, 11];

    /// <summary>The sets of a pure supporter: Vine, Silk, Wind, Spirit and Guardian.</summary>
    private static readonly short[] PureSupporterSets = [10, 11, WindSetNumber, 13, 14];

    /// <summary>
    /// The candidates of each class and build variant, computed once per game configuration: what a piece
    /// requires as dropped doesn't depend on the bot's level, only which pieces it reaches does - so a
    /// level-up only filters this list instead of scanning every item definition again. Weakly keyed by
    /// configuration, so a thrown-away configuration takes its cache with it.
    /// </summary>
    private static readonly ConditionalWeakTable<GameConfiguration, ConcurrentDictionary<(CharacterClass Class, int Variant), Candidate[]>> CandidatesByConfiguration = new();

    /// <summary>
    /// Plans the points the bot keeps per stat for its gear and its skills (see <see cref="BotSkillPlanner"/>): the
    /// invested points (above the class base) each stat should at least have.
    /// </summary>
    /// <param name="configuration">The game configuration which defines the items.</param>
    /// <param name="characterClass">The bot's character class.</param>
    /// <param name="characterName">The character name; decides the build and its weapon style.</param>
    /// <param name="characterLevel">The level which the level requirement of items is held against (see <see cref="ItemExtensions.GetLevelRequirementAttribute"/>), not the reset-aware effective level.</param>
    /// <param name="equippedItems">The items the bot wears.</param>
    /// <param name="totalPoints">All the points of the bot: those already invested and those to split now.</param>
    /// <returns>The minimum invested points per base stat; stats without a requirement are missing.</returns>
    public static Dictionary<AttributeDefinition, long> GetStatMinimums(
        GameConfiguration configuration,
        CharacterClass characterClass,
        string characterName,
        int characterLevel,
        IEnumerable<Item> equippedItems,
        long totalPoints)
    {
        var isHealer = BotBuild.IsSupportElf(characterClass, characterName);
        var wornGear = equippedItems.Where(item => !isHealer || item.Definition?.Group > LastWeaponGroup);
        if (BotBuild.IsPureSupporter(characterClass, characterName))
        {
            wornGear = wornGear.Select(item => GetTreasureCopy(item, BotStyle.PrefersAncientSet(characterName)) ?? item);
        }

        var minimums = GetWornMinimums(configuration, characterClass, wornGear);
        Merge(minimums, BotSkillPlanner.GetStatMinimums(configuration, characterClass, characterName, characterLevel, totalPoints));

        // What the bot likes doesn't depend on what it wears, so that it still wants the same after it bought a part of it.
        var wanted = ChooseCandidates(configuration, characterClass, characterName, characterLevel, totalPoints);
        if (wanted.Aggregate(minimums, (combined, candidate) => Combine(combined, candidate.Requirements)).Values.Sum() > totalPoints)
        {
            wanted = ChooseCandidates(configuration, characterClass, characterName, characterLevel, totalPoints, minimums);
        }

        foreach (var candidate in wanted)
        {
            Merge(minimums, candidate.Requirements);
        }

        return minimums;
    }

    /// <summary>
    /// Chooses the gear the bot plans for at its level: per kind - the weapon of the build's style first,
    /// then the helm, the armor, the pants, the gloves and the boots - a monster drop whose level
    /// requirement the character meets and whose stat requirements, together with what is planned
    /// already, still fit the budget (see the remarks of the class) - and the bot's points at all: the
    /// minimums of all planned gear together must not need more points than the bot has. Of those, the
    /// cheapest one for the build within <see cref="DropLevelSlack"/> drop levels of the best, or the one the
    /// bot likes most (see <see cref="BotStyle"/>). The budget is
    /// shared because the requirements add up over the stats: an energy elf's Faith Armor fits on its
    /// own, as does an agility bow, but not both with the rest of its build. A healer chooses its weapon last, among
    /// those which don't cost it another point.
    /// </summary>
    /// <param name="configuration">The game configuration which defines the items.</param>
    /// <param name="characterClass">The bot's character class.</param>
    /// <param name="characterName">The character name; decides the build and its weapon style.</param>
    /// <param name="characterLevel">The level which the level requirement of items is held against.</param>
    /// <param name="totalPoints">All the points of the bot: those already invested and those to split now.</param>
    /// <param name="planned">The minimums planned already (the worn gear and the skills); null means only the skills.</param>
    /// <returns>The chosen candidates with their requirements as invested points of the base stats.</returns>
    internal static IReadOnlyList<Candidate> ChooseCandidates(
        GameConfiguration configuration,
        CharacterClass characterClass,
        string characterName,
        int characterLevel,
        long totalPoints,
        IReadOnlyDictionary<AttributeDefinition, long>? planned = null)
    {
        var weights = BotProgression.GetStatWeights(characterClass, characterName);
        var totalWeight = weights.Sum(w => w.Weight);
        var budget = totalPoints * CandidateBudgetPercent / 100;
        long BuildShare(AttributeDefinition stat)
            => totalWeight <= 0 ? 0 : totalPoints * weights.FirstOrDefault(w => w.Stat == stat).Weight / totalWeight;

        // What the planned minimums cost beyond the build's own investment.
        long CostOf(IReadOnlyDictionary<AttributeDefinition, long> minimums)
            => minimums.Sum(m => Math.Max(0, m.Value - BuildShare(m.Key)));

        var chosenMinimums = new Dictionary<AttributeDefinition, long>(planned ?? BotSkillPlanner.GetStatMinimums(configuration, characterClass, characterName, characterLevel, totalPoints));
        var baseCost = CostOf(chosenMinimums);
        var chosen = new List<Candidate>();
        var candidates = GetCandidates(configuration, characterClass, characterName);
        var partsPerSet = GetPartsPerSet(candidates.Select(candidate => candidate.Definition));
        var isPureSupporter = BotBuild.IsPureSupporter(characterClass, characterName);
        var reachable = GetReachable(candidates, isPureSupporter, characterLevel);
        var weapons = reachable.Where(c => c.Definition.Group <= LastWeaponGroup).Select(weapon => new[] { weapon }).ToList();
        var armor = reachable.Where(c => c.Definition.Group > LastWeaponGroup).GroupBy(c => c.Definition.Group).OrderBy(kind => kind.Key);

        var style = BotStyle.GetOutfitStyle(characterClass, characterName);
        var isHealer = BotBuild.IsSupportElf(characterClass, characterName);
        var tasteBudget = totalPoints * (isHealer && !isPureSupporter ? HealerTasteBudgetPercent : TasteBudgetPercent) / 100;
        if (!isHealer)
        {
            Choose(weapons, budget);
        }

        if (style != BotOutfitStyle.Set || (!(isPureSupporter && ChooseLightSet()) && !Choose(GetSets(reachable, partsPerSet), budget)))
        {
            foreach (var kind in armor)
            {
                Choose(kind.Select(part => new[] { part }), budget);
            }
        }

        if (isHealer)
        {
            Choose(weapons, CostOf(chosenMinimums) - baseCost);
        }

        return chosen;

        // As an excellent or ancient one, or as the merchants sell it, if she doesn't have the points for that yet.
        bool ChooseLightSet()
        {
            var parts = reachable.Where(c => IsPartOfLightSet(c.Definition)).ToList();
            return Choose(GetSets(parts.Where(c => c.TreasureRequirements is not null).Select(c => c with { Requirements = c.TreasureRequirements! }), partsPerSet), budget)
                   || Choose(GetSets(parts, partsPerSet), budget);
        }

        bool Choose(IEnumerable<Candidate[]> options, long maximumCost)
        {
            // The worn gear is kept whatever it costs; only what the candidates add counts against the budget.
            var affordable = options
                .Select(parts => (Parts: parts, Combined: parts.Aggregate(chosenMinimums, (combined, part) => Combine(combined, part.Requirements))))
                .Select(option => (option.Parts, option.Combined, Cost: CostOf(option.Combined) - baseCost, DropLevel: option.Parts.Average(part => part.Definition.DropLevel)))
                .Where(option => option.Cost <= maximumCost && option.Combined.Values.Sum() <= totalPoints)
                .ToList();
            if (affordable.Count == 0)
            {
                return false;
            }

            if (style != BotOutfitStyle.Practical)
            {
                var highestCost = Math.Max(affordable.Min(option => option.Cost), CostOf(chosenMinimums) - baseCost) + tasteBudget;
                affordable.RemoveAll(option => option.Cost > highestCost);
            }

            var bestDropLevel = affordable.Max(option => option.DropLevel);
            var pick = style == BotOutfitStyle.Practical
                ? affordable
                    .Where(option => option.DropLevel >= bestDropLevel - DropLevelSlack)
                    .OrderBy(option => option.Cost)
                    .ThenByDescending(option => option.DropLevel)
                    .First()
                : affordable
                    .Where(option => option.DropLevel >= bestDropLevel - GetSetTolerance(isPureSupporter, bestDropLevel))
                    .OrderBy(option => BotStyle.GetTaste(characterName, option.Parts[0].Definition))
                    .First();
            chosen.AddRange(pick.Parts);
            chosenMinimums = pick.Combined;
            return true;
        }
    }

    /// <summary>
    /// Gets the complete armor sets between which a bot of the class can choose at the level, because the merchants sell
    /// them and they are about equally good. The points which it needs for them aren't considered. Once a pure supporter
    /// can wear one of her light sets, the ones before them are out of the question.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="characterClass">The class of the bot.</param>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="characterLevel">The level which counts for the requirements.</param>
    /// <returns>The first part of each set, the best set first.</returns>
    internal static IReadOnlyList<ItemDefinition> GetChoosableSets(GameConfiguration configuration, CharacterClass characterClass, string characterName, int characterLevel)
    {
        var candidates = GetCandidates(configuration, characterClass, characterName);
        var isPureSupporter = BotBuild.IsPureSupporter(characterClass, characterName);
        var sold = configuration.Monsters
            .Where(monster => monster is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore: not null })
            .SelectMany(monster => monster.MerchantStore!.Items)
            .Select(item => item.Definition)
            .ToHashSet();
        var sets = GetSets(
                GetReachable(candidates, isPureSupporter, characterLevel).Where(candidate => sold.Contains(candidate.Definition)),
                GetPartsPerSet(candidates.Select(candidate => candidate.Definition)))
            .Select(parts => (Definition: parts.MinBy(part => part.Definition.Group)!.Definition, DropLevel: parts.Average(part => part.Definition.DropLevel)))
            .OrderByDescending(set => set.DropLevel)
            .ToList();
        if (isPureSupporter && sets.Any(set => IsPartOfLightSet(set.Definition)))
        {
            sets.RemoveAll(set => !IsPartOfLightSet(set.Definition));
        }

        return sets
            .Where(set => set.DropLevel >= sets[0].DropLevel - GetSetTolerance(isPureSupporter, sets[0].DropLevel))
            .Select(set => set.Definition)
            .ToList();
    }

    /// <summary>
    /// Determines whether a bot would buy the item for its build. A pure supporter doesn't want the heavier sets, even
    /// if she can wear one at the moment, because each upgrade of it would take points from her energy.
    /// </summary>
    /// <param name="characterClass">The class of the bot.</param>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>true</c>, if it suits the build.</returns>
    internal static bool SuitsBuild(CharacterClass characterClass, string characterName, ItemDefinition definition)
        => !IsArmor(definition)
           || PureSupporterSets.Contains(definition.Number)
           || !BotBuild.IsPureSupporter(characterClass, characterName);

    /// <summary>
    /// Determines whether the item belongs to one of the light sets which a pure supporter wears for good: Wind, Spirit or Guardian.
    /// </summary>
    /// <param name="definition">The item.</param>
    /// <returns><c>true</c>, if it does.</returns>
    internal static bool IsPartOfLightSet(ItemDefinition definition)
        => IsArmor(definition) && definition.Number >= WindSetNumber && PureSupporterSets.Contains(definition.Number);

    /// <summary>
    /// Gets a copy of a part of a light set as it would be as an ancient or an excellent item, which has higher requirements.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="isAncient">Whether it should be ancient; otherwise, it's excellent.</param>
    /// <returns>The copy; or <c>null</c>, if the item is one already, or it doesn't belong to a set which a pure supporter keeps.</returns>
    internal static Item? GetTreasureCopy(Item item, bool isAncient)
    {
        if (item.Definition is not { } definition
            || !IsPartOfLightSet(definition)
            || item.IsExcellent()
            || item.IsAncient())
        {
            return null;
        }

        var copy = new TemporaryItem();
        copy.AssignValues(item);
        if (isAncient)
        {
            if (GetWantedAncientSet(definition)?.Items.First(part => part.ItemDefinition == definition) is not { } partOfSet)
            {
                return null;
            }

            copy.ItemSetGroups.Add(partOfSet);
        }
        else if (definition.PossibleItemOptions.SelectMany(options => options.PossibleOptions).FirstOrDefault(option => option.OptionType == ItemOptionTypes.Excellent) is { } excellentOption)
        {
            copy.ItemOptions.Add(new ItemOptionLink { ItemOption = excellentOption });
        }
        else
        {
            return null;
        }

        return copy;
    }

    /// <summary>
    /// Gets the ancient set which a part of an armor should belong to, so that the whole armor has as many bonuses as
    /// possible: the one with the most parts of this armor comes first, and the next one gets those which are left.
    /// </summary>
    /// <param name="definition">The part of the armor.</param>
    /// <returns>The ancient set, or <c>null</c> if there is none.</returns>
    internal static ItemSetGroup? GetWantedAncientSet(ItemDefinition definition)
        => definition.PossibleItemSetGroups
            .Where(DropRules.HasAncientOption)
            .OrderByDescending(set => set.Items.Count(part => part.ItemDefinition is { } other && IsArmor(other) && other.Number == definition.Number))
            .ThenBy(set => set.Name.ToString(), StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>
    /// Gets by how much a set may be worse than the best one, and still be chosen because the bot likes it. To a pure
    /// supporter, all of her sets are equally good.
    /// </summary>
    /// <param name="isPureSupporter">Whether the bot is a pure supporter.</param>
    /// <param name="best">The value of the best set.</param>
    /// <returns>The highest difference.</returns>
    internal static int GetSetTolerance(bool isPureSupporter, double best)
        => isPureSupporter ? (int)Math.Ceiling(best) : BotStyle.GetTolerance(best);

    /// <summary>
    /// Determines whether the item is a part of an armor set.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>true</c>, if it is.</returns>
    internal static bool IsArmor(ItemDefinition definition) => ArmorGroups.Contains((byte)definition.Group);

    /// <summary>
    /// Gets how many armor parts a class can wear at the same time.
    /// </summary>
    /// <param name="definitions">The items for which the class is qualified.</param>
    /// <returns>The number of parts of a complete set.</returns>
    internal static int GetPartsPerSet(IEnumerable<ItemDefinition> definitions)
        => definitions.Select(definition => (byte)definition.Group).Distinct().Count(ArmorGroups.Contains);

    /// <summary>
    /// Determines whether the item goes into the hand which doesn't hold the weapon: a shield, or the book of a summoner.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>true</c>, if it's for the other hand.</returns>
    internal static bool IsForOtherHand(ItemDefinition definition)
        => definition.Group == ShieldGroup
           || (definition.Group == LastWeaponGroup && definition.ItemSlot?.ItemSlots.Contains(InventoryConstants.LeftHandSlot) == false);

    /// <summary>
    /// Whether the item is gear whose stat requirements the planner looks at: weapons, armor pieces and -
    /// if asked for - shields; never ammunition.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <param name="includeShields">Whether shields count as well.</param>
    /// <returns><c>True</c>, if the item is planned gear.</returns>
    internal static bool IsPlannedGear(ItemDefinition definition, bool includeShields)
    {
        return definition.ItemSlot is { ItemSlots.Count: > 0 }
               && !definition.IsAmmunition
               && (definition.Group <= LastWeaponGroup
                   || ArmorGroups.Contains((byte)definition.Group)
                   || (includeShields && definition.Group == ShieldGroup));
    }

    /// <summary>
    /// Whether the player meets the item's stat and level requirements on its base stats alone. The
    /// bonuses of worn gear don't count - the item's own among them, which come off with it when the bot
    /// takes it off for a jewel or a mix - so the answer holds whatever the bot takes off.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>True</c>, if the requirements are met without any bonus.</returns>
    internal static bool MeetsRequirementsOnBaseStats(Player player, Item item)
    {
        if (player.Attributes is not { } attributes)
        {
            return false;
        }

        foreach (var (attribute, value) in item.GetRequirements(player.GameContext.Configuration))
        {
            if (attributes[BotProgression.TotalToBaseStat(attribute) ?? attribute] < value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A copy of the worn item, one item level higher (as far as the item allows).</summary>
    /// <param name="item">The worn item.</param>
    /// <returns>The copy.</returns>
    internal static Item UpgradedCopy(Item item)
    {
        var copy = new TemporaryItem();
        copy.AssignValues(item);
        copy.Level = (byte)Math.Max(item.Level, Math.Min(item.Level + 1, item.Definition!.MaximumItemLevel));
        return copy;
    }

    /// <summary>
    /// The item's stat requirements as invested points of the base stats: the requirement minus the class
    /// base. The requirement is checked against the total stat, which item and buff bonuses raise - not
    /// counting them keeps the planned value on the safe side.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="characterClass">The character class.</param>
    /// <param name="levelRequirement">The character level which the item requires.</param>
    /// <returns>The requirements; stats without one are missing.</returns>
    internal static Dictionary<AttributeDefinition, long> GetBaseStatRequirements(Item item, GameConfiguration configuration, CharacterClass characterClass, out int levelRequirement)
    {
        levelRequirement = 0;
        var result = new Dictionary<AttributeDefinition, long>();
        foreach (var (attribute, value) in item.GetRequirements(configuration))
        {
            if (attribute == configuration.GetLevelRequirementAttribute())
            {
                levelRequirement = Math.Max(levelRequirement, value);
                continue;
            }

            if (value <= 0 || BotProgression.TotalToBaseStat(attribute) is not { } baseStat)
            {
                continue;
            }

            var classBase = (long)(characterClass.StatAttributes.FirstOrDefault(a => a.Attribute == baseStat)?.BaseValue ?? 0f);
            if (value - classBase > 0)
            {
                result[baseStat] = Math.Max(result.GetValueOrDefault(baseStat), value - classBase);
            }
        }

        return result;
    }

    /// <summary>
    /// Groups the parts of the armor to sets. The parts of a set have the same number. Only complete sets are
    /// returned.
    /// </summary>
    /// <param name="parts">The armor parts.</param>
    /// <param name="partsPerSet">The number of parts of a complete set; not every class wears a helmet or gloves.</param>
    /// <returns>The complete sets.</returns>
    private static IEnumerable<Candidate[]> GetSets(IEnumerable<Candidate> parts, int partsPerSet)
        => parts
            .Where(candidate => candidate.Definition.Group > ShieldGroup)
            .GroupBy(candidate => candidate.Definition.Number)
            .Where(set => set.Select(part => part.Definition.Group).Distinct().Count() == partsPerSet)
            .Select(set => set.ToArray());

    /// <summary>
    /// Gets the candidates which the bot could wear at its level, as far as they suit its build.
    /// </summary>
    private static List<Candidate> GetReachable(IReadOnlyCollection<Candidate> candidates, bool isPureSupporter, int characterLevel)
        => candidates
            .Where(candidate => candidate.Definition.DropLevel <= characterLevel
                                && candidate.LevelRequirement <= characterLevel
                                && (!isPureSupporter || !IsArmor(candidate.Definition) || PureSupporterSets.Contains(candidate.Definition.Number)))
            .ToList();

    /// <summary>
    /// All the gear a bot of the class and build could ever plan for - monster drops of its weapon style
    /// and the armor pieces it is qualified for - with their requirements as dropped (cached, see
    /// <see cref="CandidatesByConfiguration"/>).
    /// </summary>
    private static Candidate[] GetCandidates(GameConfiguration configuration, CharacterClass characterClass, string characterName)
    {
        var byBuild = CandidatesByConfiguration.GetValue(configuration, _ => new ConcurrentDictionary<(CharacterClass Class, int Variant), Candidate[]>());
        return byBuild.GetOrAdd(
            (characterClass, BotBuild.GetVariant(characterName)),
            _ => CreateCandidates(configuration, characterClass, characterName));
    }

    private static Candidate[] CreateCandidates(GameConfiguration configuration, CharacterClass characterClass, string characterName)
    {
        var offers = configuration.Monsters
            .Where(m => m is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore: not null })
            .SelectMany(m => m.MerchantStore!.Items)
            .Where(i => i.Definition is not null)
            .ToLookup(i => i.Definition!);
        return configuration.Items
            .Where(d => d.DropsFromMonsters
                        && d.QualifiedCharacters.Contains(characterClass)
                        && IsPlannedGear(d, includeShields: false)
                        && !IsForOtherHand(d)
                        && (d.Group > LastWeaponGroup || BotProgression.IsPreferredWeaponGroup(characterClass, characterName, (byte)d.Group)))
            .Select(d => ToCandidate(d, offers[d], configuration, characterClass))
            .ToArray();
    }

    /// <summary>
    /// The candidate as the merchants sell it, with the lowest requirements among their offers, because the bot
    /// can count on them. If nobody sells it, as it would drop at its lowest: +0, without options.
    /// </summary>
    private static Candidate ToCandidate(ItemDefinition definition, IEnumerable<Item> offers, GameConfiguration configuration, CharacterClass characterClass)
    {
        return offers
            .DefaultIfEmpty(new TemporaryItem { Definition = definition })
            .Select(item => new Candidate(definition, GetBaseStatRequirements(item, configuration, characterClass, out var levelRequirement), levelRequirement, GetTreasureRequirements(item)))
            .OrderBy(candidate => candidate.Requirements.Values.Sum())
            .ThenBy(candidate => candidate.LevelRequirement)
            .First();

        // An ancient item requires a bit more than an excellent one.
        Dictionary<AttributeDefinition, long>? GetTreasureRequirements(Item offer)
        {
            if (!BotBuild.IsElf(characterClass) || (GetTreasureCopy(offer, true) ?? GetTreasureCopy(offer, false)) is not { } treasure)
            {
                return null;
            }

            treasure.Level = Math.Max(offer.Level, PlannedItemLevel);
            return GetBaseStatRequirements(treasure, configuration, characterClass, out _);
        }
    }

    /// <summary>The minimums of the worn gear: its requirements one item level up.</summary>
    private static Dictionary<AttributeDefinition, long> GetWornMinimums(GameConfiguration configuration, CharacterClass characterClass, IEnumerable<Item> equippedItems)
    {
        var minimums = new Dictionary<AttributeDefinition, long>();
        foreach (var item in equippedItems)
        {
            if (item.Definition is { } definition && IsPlannedGear(definition, includeShields: true))
            {
                Merge(minimums, GetBaseStatRequirements(UpgradedCopy(item), configuration, characterClass, out _));
            }
        }

        return minimums;
    }

    /// <summary>A copy of the minimums, raised by the requirements.</summary>
    private static Dictionary<AttributeDefinition, long> Combine(IReadOnlyDictionary<AttributeDefinition, long> minimums, IReadOnlyDictionary<AttributeDefinition, long> requirements)
    {
        var combined = new Dictionary<AttributeDefinition, long>(minimums);
        Merge(combined, requirements);
        return combined;
    }

    /// <summary>Raises each minimum to the requirement, where the requirement is higher.</summary>
    private static void Merge(Dictionary<AttributeDefinition, long> minimums, IReadOnlyDictionary<AttributeDefinition, long> requirements)
    {
        foreach (var (stat, value) in requirements)
        {
            minimums[stat] = Math.Max(minimums.GetValueOrDefault(stat), value);
        }
    }

    /// <summary>
    /// A piece of gear the bot could find at its level, with what it requires as dropped.
    /// </summary>
    /// <param name="Definition">The item definition.</param>
    /// <param name="Requirements">The stat requirements as invested points of the base stats.</param>
    /// <param name="LevelRequirement">The character level the item requires.</param>
    /// <param name="TreasureRequirements">The stat requirements after it became excellent or ancient and was upgraded, for the light sets of a pure supporter.</param>
    internal sealed record Candidate(ItemDefinition Definition, Dictionary<AttributeDefinition, long> Requirements, int LevelRequirement, Dictionary<AttributeDefinition, long>? TreasureRequirements = null);
}
