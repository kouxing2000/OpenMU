// <copyright file="BotStyle.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;

/// <summary>
/// The personal style of a bot: what it likes to wear and to fight with, and how it spends its points
/// different from the others of its build. It follows from the name, so that a bot keeps it forever.
/// </summary>
internal static class BotStyle
{
    /// <summary>
    /// The share of the bots which wear the parts of a single set.
    /// </summary>
    private const int SetPercent = 60;

    /// <summary>
    /// The share of the bots which combine the parts of different sets.
    /// </summary>
    private const int MixedPercent = 25;

    /// <summary>
    /// The share of the fighters who could carry a shield, but take a second weapon instead.
    /// </summary>
    private const int TwoWeaponsPercent = 40;

    /// <summary>
    /// By how much a share of the points is higher or lower than in the build at most.
    /// </summary>
    private const int MaximumDeviationPercent = 15;

    /// <summary>
    /// Items count as equally good, as long as they are worse than the best one by not more than this fraction.
    /// </summary>
    private const int ToleranceDivisor = 3;

    /// <summary>
    /// The least tolerance, so that there is a choice at the low levels, too.
    /// </summary>
    private const int MinimumTolerance = 12;

    /// <summary>
    /// The lowest number of skills with which a bot hunts on a day.
    /// </summary>
    private const int MinimumSkillsPerDay = 3;

    /// <summary>
    /// The highest number of skills with which a bot hunts on a day.
    /// </summary>
    private const int MaximumSkillsPerDay = 5;

    /// <summary>
    /// Decides about different things independently of each other.
    /// </summary>
    private enum Topic : uint
    {
        Outfit = 1,
        TwoWeapons,
        Build,
        Deviation,
        Taste,
        Jewelry,
        AncientSet,
        SkillOfTheDay,
        NumberOfSkills,
    }

    /// <summary>
    /// Gets how the bot chooses its armor.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <returns>The style.</returns>
    public static BotOutfitStyle GetOutfitStyle(string characterName)
        => BotChoices.Get(characterName).Outfit ?? (GetHash(characterName, Topic.Outfit) % 100) switch
        {
            < SetPercent => BotOutfitStyle.Set,
            < SetPercent + MixedPercent => BotOutfitStyle.Mixed,
            _ => BotOutfitStyle.Practical,
        };

    /// <summary>
    /// Gets how the bot chooses its armor. A pure supporter always wants a complete set, unless it was told otherwise.
    /// </summary>
    /// <param name="characterClass">The class of the bot.</param>
    /// <param name="characterName">The name of the bot.</param>
    /// <returns>The style.</returns>
    public static BotOutfitStyle GetOutfitStyle(CharacterClass? characterClass, string characterName)
        => BotChoices.Get(characterName).Outfit is null && BotBuild.IsPureSupporter(characterClass, characterName)
            ? BotOutfitStyle.Set
            : GetOutfitStyle(characterName);

    /// <summary>
    /// Determines whether a pure supporter makes ancient items out of her armor. The other half makes excellent ones.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <returns><c>true</c>, if she wants an ancient set.</returns>
    public static bool PrefersAncientSet(string characterName) => GetHash(characterName, Topic.AncientSet) % 2 == 0;

    /// <summary>
    /// Determines whether the bot fights with a weapon in each hand, as long as they are one-handed.
    /// </summary>
    /// <param name="characterClass">The class of the bot.</param>
    /// <param name="characterName">The name of the bot.</param>
    /// <returns><c>true</c>, if it takes a second weapon instead of a shield.</returns>
    public static bool PrefersTwoWeapons(CharacterClass characterClass, string characterName)
        => BotBuild.GetLine(characterClass) switch
        {
            BotClassNumbers.RageFighterNumber => true,
            BotClassNumbers.DarkKnightNumber or BotClassNumbers.MagicGladiatorNumber
                => BotProgression.IsPreferredWeaponGroup(characterClass, characterName, 0)
                   && (BotChoices.Get(characterName).TwoWeapons ?? (GetHash(characterName, Topic.TwoWeapons) % 100 < TwoWeaponsPercent)),
            _ => false,
        };

    /// <summary>
    /// Gets by how much an item may be worse than the best one, and still be chosen because the bot likes it.
    /// </summary>
    /// <param name="best">The value of the best item.</param>
    /// <returns>The highest difference.</returns>
    public static int GetTolerance(double best) => Math.Max(MinimumTolerance, (int)best / ToleranceDivisor);

    /// <summary>
    /// Gets how much the bot likes an item, the lower the better. All parts of a set get the same value, unless
    /// the bot combines different ones.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="definition">The item.</param>
    /// <returns>The value.</returns>
    public static uint GetTaste(string characterName, ItemDefinition definition)
    {
        if (definition.Group > BotGearPlanner.ShieldGroup && definition.Number == BotChoices.Get(characterName).FavoriteSet)
        {
            return 0;
        }

        var isPartOfSet = definition.Group > BotGearPlanner.ShieldGroup && GetOutfitStyle(characterName) != BotOutfitStyle.Mixed;
        var item = ((uint)definition.Number << 8) + (isPartOfSet ? BotGearPlanner.ShieldGroup + 1u : definition.Group);
        return GetHash(characterName, Topic.Taste, item);
    }

    /// <summary>
    /// Gets which of the builds of its class a bot follows.
    /// </summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="count">The number of builds.</param>
    /// <returns>The index of the build.</returns>
    public static int GetBuildIndex(string characterName, int count)
        => BotChoices.Get(characterName).Build is { } choice && choice < count
            ? choice
            : (int)(GetHash(characterName, Topic.Build) % count);

    /// <summary>
    /// Gets a personal value for one of the decisions about a pendant or a ring.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="slot">The slot, so that the two rings differ.</param>
    /// <param name="value">What is decided about.</param>
    /// <returns>The value; when it is about one of several things, the bot likes the lowest one most.</returns>
    public static uint GetJewelryTaste(string characterName, byte slot, uint value)
        => GetHash(characterName, Topic.Jewelry, ((uint)slot << 16) + value);

    /// <summary>
    /// Gets how much the bot feels like using a skill on a day, the lower the better.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="day">The day.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <returns>The value.</returns>
    public static uint GetSkillTaste(string characterName, DateOnly day, short skillNumber)
        => GetHash(characterName, Topic.SkillOfTheDay, ((uint)day.DayNumber << 10) + (uint)skillNumber);

    /// <summary>
    /// Gets between how many skills the bot changes on a day.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="day">The day.</param>
    /// <returns>The number of skills.</returns>
    public static int GetNumberOfSkills(string characterName, DateOnly day)
        => MinimumSkillsPerDay + (int)(GetHash(characterName, Topic.NumberOfSkills, (uint)day.DayNumber) % (MaximumSkillsPerDay - MinimumSkillsPerDay + 1));

    /// <summary>
    /// Picks one of the builds, and varies its shares, so that hardly any bot spends its points like another one.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="builds">The builds; the first entry of each is the primary stat.</param>
    /// <returns>The personal shares, which add up to 100.</returns>
    public static (AttributeDefinition Stat, int Weight)[] GetPersonalBuild(string characterName, params (AttributeDefinition Stat, int Weight)[][] builds)
    {
        var build = builds[GetBuildIndex(characterName, builds.Length)];
        var result = new (AttributeDefinition Stat, int Weight)[build.Length];
        var remaining = 100;
        for (var i = 1; i < build.Length; i++)
        {
            var deviation = (int)(GetHash(characterName, Topic.Deviation, (uint)i) % ((2 * MaximumDeviationPercent) + 1)) - MaximumDeviationPercent;
            var weight = Math.Max(1, (int)Math.Round(build[i].Weight * (100 + deviation) / 100.0));
            result[i] = (build[i].Stat, weight);
            remaining -= weight;
        }

        result[0] = (build[0].Stat, remaining);
        return result;
    }

    /// <summary>
    /// The hash code of a string differs after each start of the server, so it can't be used here.
    /// </summary>
    private static uint GetHash(string characterName, Topic topic, uint value = 0)
    {
        unchecked
        {
            var hash = characterName.Aggregate(2166136261u, (current, character) => (current ^ character) * 16777619u);
            hash = (hash ^ (uint)topic) * 16777619u;
            hash = (hash ^ value) * 2654435761u;
            hash = (hash ^ (hash >> 16)) * 2246822519u;
            hash = (hash ^ (hash >> 13)) * 3266489917u;
            return hash ^ (hash >> 16);
        }
    }
}
