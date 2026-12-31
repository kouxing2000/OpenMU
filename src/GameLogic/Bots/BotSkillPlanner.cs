// <copyright file="BotSkillPlanner.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Attributes;

/// <summary>
/// Plans how many stat points a bot needs to learn the skills of its class. The shares of its build alone don't
/// care about that: a Dark Lord who puts 2 % of its points into energy never learns more than its first skill.
/// </summary>
/// <remarks>
/// Only the stats besides the main one of the build are planned. A skill which needs more of the main stat is learned
/// when the build gets there, so that a wizard who likes agility doesn't become one like all others.
/// </remarks>
internal static class BotSkillPlanner
{
    /// <summary>
    /// The highest share of all a bot's points which it spends for skills, beyond what the build invests into the
    /// stats anyway. The cheapest skills come first, the others when the bot has more points.
    /// </summary>
    private const int BudgetPercent = 15;

    /// <summary>
    /// The requirements of the skills of each class. They are weakly keyed by the configuration, like the
    /// candidates of the <see cref="BotGearPlanner"/>.
    /// </summary>
    private static readonly ConditionalWeakTable<GameConfiguration, ConcurrentDictionary<CharacterClass, LearnableSkill[]>> SkillsByConfiguration = new();

    /// <summary>
    /// Plans the points which the bot keeps for its skills: the invested points (above the class base) which each stat
    /// should at least have.
    /// </summary>
    /// <param name="configuration">The game configuration which defines the skills.</param>
    /// <param name="characterClass">The class of the bot.</param>
    /// <param name="characterName">The name of the bot; decides the build.</param>
    /// <param name="characterLevel">The level of the bot.</param>
    /// <param name="totalPoints">All the points of the bot: those already invested and those to split now.</param>
    /// <returns>The minimum invested points per base stat.</returns>
    public static Dictionary<AttributeDefinition, long> GetStatMinimums(
        GameConfiguration configuration,
        CharacterClass characterClass,
        string characterName,
        int characterLevel,
        long totalPoints)
    {
        var minimums = new Dictionary<AttributeDefinition, long>();
        var weights = BotProgression.GetStatWeights(characterClass, characterName);
        var mainStat = weights[0].Stat;
        var totalWeight = weights.Sum(weight => weight.Weight);
        var budget = totalPoints * BudgetPercent / 100;

        var suitableSkills = GetSkills(configuration, characterClass)
            .Where(skill => skill.LevelRequirement <= characterLevel
                            && IsSuitable(skill.Skill, mainStat)
                            && skill.Requirements.GetValueOrDefault(mainStat) <= GetShare(mainStat))
            .OrderBy(skill => GetCost(skill.Requirements));
        foreach (var skill in suitableSkills)
        {
            var combined = new Dictionary<AttributeDefinition, long>(minimums);
            foreach (var (stat, value) in skill.Requirements.Where(requirement => requirement.Key != mainStat))
            {
                combined[stat] = Math.Max(combined.GetValueOrDefault(stat), value);
            }

            if (GetCost(combined) <= budget && combined.Values.Sum() <= totalPoints)
            {
                minimums = combined;
            }
        }

        return minimums;

        long GetShare(AttributeDefinition stat) => totalPoints * weights.FirstOrDefault(weight => weight.Stat == stat).Weight / totalWeight;

        long GetCost(IReadOnlyDictionary<AttributeDefinition, long> requirements)
            => requirements.Sum(requirement => Math.Max(0, requirement.Value - GetShare(requirement.Key)));
    }

    /// <summary>
    /// Determines whether the skill is of use for the build. A Magic Gladiator with a sword gets nothing out of spells, and
    /// one with a staff nothing out of the skills of a sword.
    /// </summary>
    private static bool IsSuitable(Skill skill, AttributeDefinition mainStat)
        => !BotProgression.IsAttackSkill(skill)
           || (skill.DamageType is DamageType.Wizardry or DamageType.Curse) == (mainStat == Stats.BaseEnergy);

    private static LearnableSkill[] GetSkills(GameConfiguration configuration, CharacterClass characterClass)
        => SkillsByConfiguration
            .GetValue(configuration, _ => new ConcurrentDictionary<CharacterClass, LearnableSkill[]>())
            .GetOrAdd(characterClass, _ => CreateSkills(configuration, characterClass).ToArray());

    private static IEnumerable<LearnableSkill> CreateSkills(GameConfiguration configuration, CharacterClass characterClass)
    {
        var grantingItems = BotProgression.GetGrantingItems(configuration);
        foreach (var skill in configuration.Skills)
        {
            // The monsters of the Orbs of Summoning are left to the shares of the build. There is always a stronger one.
            if (skill.SkillType == SkillType.SummonMonster
                || !skill.QualifiedCharacters.Contains(characterClass)
                || !BotProgression.MayBotOwnSkill(skill))
            {
                continue;
            }

            // The orb or scroll can require more than the skill itself.
            var item = grantingItems.GetValueOrDefault(skill.Number)?
                .FirstOrDefault(definition => BotProgression.IsConsumableSkillGrant(definition) && definition.QualifiedCharacters.Contains(characterClass));
            var requirements = new Dictionary<AttributeDefinition, long>();
            var levelRequirement = 0;
            if (item is not null)
            {
                requirements = BotGearPlanner.GetBaseStatRequirements(new TemporaryItem { Definition = item }, configuration, characterClass, out levelRequirement);
            }

            foreach (var requirement in skill.Requirements)
            {
                if (requirement.Attribute == Stats.Level)
                {
                    levelRequirement = Math.Max(levelRequirement, requirement.MinimumValue);
                }
                else if (requirement.Attribute is { } attribute && BotProgression.TotalToBaseStat(attribute) is { } stat)
                {
                    var classBase = (long)(characterClass.StatAttributes.FirstOrDefault(a => a.Attribute == stat)?.BaseValue ?? 0f);
                    requirements[stat] = Math.Max(requirements.GetValueOrDefault(stat), requirement.MinimumValue - classBase);
                }
            }

            if (requirements.Values.Any(value => value > 0))
            {
                yield return new LearnableSkill(skill, requirements, levelRequirement);
            }
        }
    }

    /// <summary>
    /// A skill which the bot could learn.
    /// </summary>
    /// <param name="Skill">The skill.</param>
    /// <param name="Requirements">The requirements as invested points of the base stats.</param>
    /// <param name="LevelRequirement">The required level.</param>
    private sealed record LearnableSkill(Skill Skill, Dictionary<AttributeDefinition, long> Requirements, int LevelRequirement);
}
