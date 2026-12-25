// <copyright file="BotTeamPicker.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Picks the bots for the team of a player: of the own camp, with a similar level, close to the player, and
/// from different classes, including an elf who heals.
/// </summary>
internal static class BotTeamPicker
{
    /// <summary>
    /// Bots whose level differs from the one of the player by the same number of these steps count as
    /// equally strong, so that the distance decides between them.
    /// </summary>
    private const int LevelStep = 30;

    /// <summary>
    /// By how many level steps a healer or another class may be further away from the level of the player than
    /// the bots with the best level, so that nobody comes who is much weaker than the others.
    /// </summary>
    private const int ToleratedLevelSteps = 2;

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
    {
        var ownCamp = camps?.GetCamp(leader) ?? BotCamp.Ally;
        var ranked = bots
            .OrderBy(bot => camps?.GetCamp(bot) is { } camp && camp != ownCamp ? 1 : 0)
            .ThenBy(GetLevelSteps)
            .ThenBy(bot => ReferenceEquals(bot.CurrentMap, leader.CurrentMap) ? bot.GetDistanceTo(leader.Position) : double.MaxValue)
            .ThenBy(bot => Math.Abs(bot.Level - leader.Level))
            .ToList();
        if (ranked.Count == 0 || count <= 0)
        {
            return [];
        }

        var maximumSteps = GetLevelSteps(ranked[Math.Min(count, ranked.Count) - 1]) + ToleratedLevelSteps;
        var candidates = ranked.Where(bot => GetLevelSteps(bot) <= maximumSteps).ToList();
        var picked = new List<OfflinePlayer>();
        if (!members.OfType<OfflinePlayer>().Any(BotBuild.IsSupportElf)
            && candidates.FirstOrDefault(BotBuild.IsSupportElf) is { } healer)
        {
            picked.Add(healer);
        }

        var builds = members.Concat(picked).Select(BotBuild.GetBuildKey).ToHashSet();
        foreach (var bot in candidates.Where(bot => !BotBuild.IsSupportElf(bot)))
        {
            if (picked.Count < count && builds.Add(BotBuild.GetBuildKey(bot)))
            {
                picked.Add(bot);
            }
        }

        // When there aren't enough different classes, anybody is welcome.
        picked.AddRange(ranked.Except(picked).Take(count - picked.Count).ToList());
        return picked;

        int GetLevelSteps(OfflinePlayer bot) => Math.Abs(bot.Level - leader.Level) / LevelStep;
    }
}
