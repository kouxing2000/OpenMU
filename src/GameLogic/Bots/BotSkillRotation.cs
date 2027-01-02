// <copyright file="BotSkillRotation.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;

/// <summary>
/// Lets a bot hunt with different skills, like a player who feels like trying something else. Each day it likes
/// three to five of its skills most, and changes between them every now and then. A skill which is much worse than
/// its strongest one in the current situation stays out, so that the bot is not a burden for its team.
/// </summary>
internal sealed class BotSkillRotation
{
    /// <summary>
    /// The share of the strongest skill which another one must be worth at least. It allows the slow skills of the
    /// knights, but no skill for a single target in the middle of a pack.
    /// </summary>
    internal const float MinimumShare = 0.4f;

    /// <summary>
    /// A bot has at least that many skills to choose from, if it knows enough of them.
    /// </summary>
    private const int MinimumChoice = 3;

    /// <summary>
    /// The number of monsters in a usual pack. The skills of the day must be good for it.
    /// </summary>
    private const int UsualPack = 2;

    /// <summary>
    /// A skill which hits a single target once and adds less damage than this is one of the first spells, like
    /// Fire Ball, or belongs to a simple weapon. Nobody uses it anymore when he knows better ones.
    /// </summary>
    private const int BeginnerDamage = 25;

    private const int MinimumSeconds = 20;

    private const int MaximumSeconds = 45;

    private short? _currentSkill;

    private DateTime _changeAt;

    /// <summary>
    /// Chooses the skill for the next attack.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="options">The skills which the bot could use with its points and its weapon.</param>
    /// <param name="targets">The number of monsters around the target.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The skill, or <see langword="null"/>, if none of the skills of this day fits.</returns>
    public SkillEntry? Choose(string characterName, IReadOnlyList<Option> options, int targets, DateTime now)
    {
        var best = options.Where(option => option.IsUsable).Select(option => option.GetScore(targets)).DefaultIfEmpty().Max();
        bool IsGoodEnough(Option option) => option.IsUsable && option.GetScore(targets) >= best * MinimumShare;

        var current = now < this._changeAt ? options.FirstOrDefault(option => option.Number == this._currentSkill) : default;
        if (current.Entry is not null && IsGoodEnough(current))
        {
            return current.Entry;
        }

        var skillsOfTheDay = GetSkillsOfTheDay(characterName, options, DateOnly.FromDateTime(now.ToLocalTime()));
        var choice = skillsOfTheDay.Where(IsGoodEnough).ToList();
        if (choice.Count == 0)
        {
            return null;
        }

        if (current.Entry is not null && !current.IsUsable)
        {
            // It comes back to its skill as soon as it can use it again.
            return choice[0].Entry;
        }

        // The better the skill, the more often the bot changes to it, and the longer it stays with it.
        var others = choice.Where(option => option.Number != this._currentSkill).ToList();
        var next = others.Count > 0 ? SelectByScore(others, targets) : choice[0];
        this._currentSkill = next.Number;
        this._changeAt = now.AddSeconds(Rand.NextInt(MinimumSeconds, MaximumSeconds) * next.GetScore(targets) / best);
        return next.Entry;
    }

    /// <summary>
    /// Gets the skills which the bot likes on a day, the favorite one first.
    /// </summary>
    /// <param name="characterName">The name of the bot.</param>
    /// <param name="options">The skills which the bot could use with its points and its weapon.</param>
    /// <param name="day">The day.</param>
    /// <returns>The skills of the day.</returns>
    internal static IReadOnlyList<Option> GetSkillsOfTheDay(string characterName, IReadOnlyList<Option> options, DateOnly day)
    {
        // Whoever knows only a few good skills fills up with weaker ones, and with the first spells at last.
        var ranked = options
            .OrderBy(option => option.IsForBeginners)
            .ThenByDescending(option => option.GetScore(UsualPack))
            .ToList();
        var best = ranked.Select(option => option.GetScore(UsualPack)).DefaultIfEmpty().Max();
        var worthy = ranked.Count(option => !option.IsForBeginners && option.GetScore(UsualPack) >= best * MinimumShare);
        return ranked
            .Take(Math.Max(worthy, MinimumChoice))
            .OrderBy(option => BotStyle.GetSkillTaste(characterName, day, option.Number))
            .Take(BotStyle.GetNumberOfSkills(characterName, day))
            .ToList();
    }

    /// <summary>
    /// Selects one of the skills by chance. One which is worth half as much as another is selected a quarter as often.
    /// </summary>
    private static Option SelectByScore(IReadOnlyList<Option> options, int targets)
    {
        var weights = options.Select(option => Math.Pow(option.GetScore(targets), 2)).ToList();
        var value = Rand.NextDouble() * weights.Sum();
        for (var i = 0; i < options.Count - 1; i++)
        {
            value -= weights[i];
            if (value < 0)
            {
                return options[i];
            }
        }

        return options[^1];
    }

    /// <summary>
    /// A skill which the bot could use.
    /// </summary>
    /// <param name="Entry">The entry in the skill list.</param>
    /// <param name="ScorePerTarget">What the skill is worth for a single target.</param>
    /// <param name="MaximumTargets">How many targets it can hit.</param>
    /// <param name="IsUsable">Whether the bot can use it right now. It may have too little mana, or has to wait.</param>
    internal readonly record struct Option(SkillEntry Entry, float ScorePerTarget, int MaximumTargets, bool IsUsable)
    {
        /// <summary>
        /// Gets the number of the skill, which stays the same when the bot strengthens it with master points.
        /// </summary>
        public short Number => this.BaseSkill.Number;

        /// <summary>
        /// Gets a value indicating whether the skill is only good for a beginner.
        /// </summary>
        public bool IsForBeginners
            => this.MaximumTargets == 1 && this.BaseSkill is { NumberOfHitsPerAttack: <= 1, AttackDamage: < BeginnerDamage };

        private Skill BaseSkill => this.Entry.Skill!.GetBaseSkill();

        /// <summary>
        /// Gets what the skill is worth against a pack of monsters.
        /// </summary>
        /// <param name="targets">The number of monsters.</param>
        /// <returns>The worth.</returns>
        public float GetScore(int targets) => this.ScorePerTarget * Math.Clamp(targets, 1, this.MaximumTargets);
    }
}
