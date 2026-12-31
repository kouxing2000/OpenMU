// <copyright file="BotTeamPicker.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Picks the bots for the team of a player: an elf who heals and strengthens the others, and then bots with a
/// similar level, of the own camp, and from different classes. Which classes come is random, but Magic Gladiators come
/// last, because they fight like the wizards or the knights.
/// </summary>
internal static class BotTeamPicker
{
    /// <summary>
    /// Bots whose level differs from the one of the player by the same number of these steps count as
    /// equally strong, so that something else decides between them. The steps are smaller for a weak player, to
    /// whom a few levels matter more.
    /// </summary>
    private const int MaximumLevelStep = 30;

    /// <summary>
    /// The smallest level step, so that a new character starts together with other beginners.
    /// </summary>
    private const int MinimumLevelStep = 3;

    /// <summary>
    /// The level step is the level of the player divided by this number.
    /// </summary>
    private const int LevelStepDivisor = 5;

    /// <summary>
    /// By how many level steps another class or build may be further away from the level of the player than
    /// the bots with the best level, so that nobody comes who is much weaker than the others.
    /// </summary>
    private const int ToleratedLevelSteps = 1;

    /// <summary>
    /// A bot of the enemy camp is only taken when all others are at least this many level steps further away.
    /// </summary>
    private const int EnemyPenaltySteps = 3;

    /// <summary>
    /// Picks the bots.
    /// </summary>
    /// <param name="leader">The player who leads the team.</param>
    /// <param name="members">The members of the player's party, including the player.</param>
    /// <param name="bots">The bots which are free.</param>
    /// <param name="camps">The camps of the bot guilds, or <c>null</c> if there are none.</param>
    /// <param name="count">The wanted number of bots.</param>
    /// <returns>The picked bots.</returns>
    public static List<OfflinePlayer> Pick(Player leader, IReadOnlyCollection<Player> members, IEnumerable<OfflinePlayer> bots, BotCamps? camps, int count)
        => Pick(leader, members, [], bots.Select(bot => BotCandidate.Create(bot, camps)), camps, count).Select(candidate => candidate.Bot!).ToList();

    /// <summary>
    /// Picks the bots, also some which aren't in the game at the moment.
    /// </summary>
    /// <param name="leader">The player who leads the team.</param>
    /// <param name="members">The members of the player's party, including the player.</param>
    /// <param name="newMembers">The bots which were picked before.</param>
    /// <param name="bots">The bots which are free.</param>
    /// <param name="camps">The camps of the bot guilds, or <c>null</c> if there are none.</param>
    /// <param name="count">The wanted number of bots.</param>
    /// <returns>The picked bots.</returns>
    public static List<BotCandidate> Pick(Player leader, IReadOnlyCollection<Player> members, IReadOnlyCollection<BotCandidate> newMembers, IEnumerable<BotCandidate> bots, BotCamps? camps, int count)
    {
        var ownCamp = camps?.GetCamp(leader) ?? BotCamp.Ally;
        var levelStep = Math.Clamp(leader.Level / LevelStepDivisor, MinimumLevelStep, MaximumLevelStep);
        var all = bots.ToList();
        var roles = all.Select(GetRole).Distinct().OrderBy(_ => Rand.NextInt(0, int.MaxValue)).ToList();
        var ranked = all
            .OrderBy(GetSteps)
            .ThenBy(bot => roles.IndexOf(GetRole(bot)))
            .ThenBy(candidate => candidate.Bot is { } bot && ReferenceEquals(bot.CurrentMap, leader.CurrentMap) ? bot.GetDistanceTo(leader.Position) : double.MaxValue)
            .ThenBy(bot => Math.Abs(bot.Level - leader.Level))
            .ToList();
        if (ranked.Count == 0 || count <= 0)
        {
            return [];
        }

        var maximumSteps = GetSteps(ranked[Math.Min(count, ranked.Count) - 1]) + ToleratedLevelSteps;
        var candidates = ranked.Where(bot => GetSteps(bot) <= maximumSteps && !bot.IsHealer && bot.BuildKey.Line != BotClassNumbers.MagicGladiatorNumber).ToList();
        var picked = new List<BotCandidate>();
        if (!members.OfType<OfflinePlayer>().Any(BotBuild.IsSupportElf)
            && !newMembers.Any(candidate => candidate.IsHealer)
            && ranked.FirstOrDefault(candidate => candidate.IsHealer) is { } healer)
        {
            // The team always needs one, so it comes even when its level isn't similar.
            picked.Add(healer);
        }

        // First one of each class which is missing, then another build of the same classes.
        AddDifferent(BotBuild.GetRole);
        AddDifferent(build => build);

        // When there aren't enough different ones, anybody is welcome.
        AddFirst(candidates);
        AddFirst(ranked);
        return picked;

        void AddFirst(List<BotCandidate> source) => picked.AddRange(source.Except(picked).Take(count - picked.Count).ToList());

        void AddDifferent(Func<(byte Line, int Slot), (byte Line, int Slot)> getKey)
        {
            var keys = members.Select(BotBuild.GetBuildKey)
                .Concat(newMembers.Concat(picked).Select(candidate => candidate.BuildKey))
                .Select(getKey)
                .ToHashSet();
            foreach (var bot in candidates.Except(picked).ToList())
            {
                if (picked.Count < count && keys.Add(getKey(bot.BuildKey)))
                {
                    picked.Add(bot);
                }
            }
        }

        static (byte Line, int Slot) GetRole(BotCandidate bot) => BotBuild.GetRole(bot.BuildKey);

        int GetSteps(BotCandidate bot)
            => (Math.Abs(bot.Level - leader.Level) / levelStep) + (bot.Camp is { } camp && camp != ownCamp ? EnemyPenaltySteps : 0);
    }
}
