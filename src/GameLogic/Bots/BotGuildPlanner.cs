// <copyright file="BotGuildPlanner.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The pure decisions behind the founding of the bot guilds: which camp a bot joins, who leads a guild,
/// and how many members each guild gets.
/// </summary>
internal static class BotGuildPlanner
{
    /// <summary>
    /// Splits the bots into the two camps, so that both get the same number of members (difference at
    /// most one) and a similar strength.
    /// </summary>
    /// <typeparam name="T">The type of a bot.</typeparam>
    /// <param name="bots">The bots without a camp.</param>
    /// <param name="getLevel">Gets the level of a bot.</param>
    /// <param name="allyCount">The number of bots which already belong to the ally camp.</param>
    /// <param name="enemyCount">The number of bots which already belong to the enemy camp.</param>
    /// <returns>The new members of both camps, the strongest first.</returns>
    public static (List<T> Ally, List<T> Enemy) SplitIntoCamps<T>(IEnumerable<T> bots, Func<T, int> getLevel, int allyCount, int enemyCount)
    {
        var ally = new List<T>();
        var enemy = new List<T>();
        var allyLevels = 0L;
        var enemyLevels = 0L;
        foreach (var bot in bots.OrderByDescending(getLevel))
        {
            var allySize = allyCount + ally.Count;
            var enemySize = enemyCount + enemy.Count;
            if (allySize < enemySize || (allySize == enemySize && allyLevels <= enemyLevels))
            {
                ally.Add(bot);
                allyLevels += getLevel(bot);
            }
            else
            {
                enemy.Add(bot);
                enemyLevels += getLevel(bot);
            }
        }

        return (ally, enemy);
    }

    /// <summary>
    /// Determines how many guilds a camp should have. Both camps get the same number, so the camp with
    /// fewer suitable masters decides.
    /// </summary>
    /// <param name="wanted">The configured number of guilds per camp.</param>
    /// <param name="allyGuilds">The number of guilds which the ally camp already has.</param>
    /// <param name="allyMasters">The number of bots of the ally camp which could found a guild.</param>
    /// <param name="enemyGuilds">The number of guilds which the enemy camp already has.</param>
    /// <param name="enemyMasters">The number of bots of the enemy camp which could found a guild.</param>
    /// <returns>The number of guilds per camp.</returns>
    public static int GetGuildsPerCamp(int wanted, int allyGuilds, int allyMasters, int enemyGuilds, int enemyMasters)
        => Math.Min(wanted, Math.Min(allyGuilds + allyMasters, enemyGuilds + enemyMasters));

    /// <summary>
    /// Picks the masters of the new guilds, spread evenly over the levels of the suitable bots.
    /// </summary>
    /// <typeparam name="T">The type of a bot.</typeparam>
    /// <param name="candidates">The suitable bots, the strongest first.</param>
    /// <param name="count">The number of masters.</param>
    /// <returns>The masters, the strongest first.</returns>
    public static List<T> PickMasters<T>(IReadOnlyList<T> candidates, int count)
    {
        count = Math.Min(count, candidates.Count);
        return Enumerable.Range(0, count).Select(index => candidates[index * candidates.Count / count]).ToList();
    }

    /// <summary>
    /// Determines how many of the new members each guild gets, so that the guilds of a camp end up with
    /// similar sizes.
    /// </summary>
    /// <param name="currentSizes">The current sizes of the guilds.</param>
    /// <param name="newMembers">The number of new members.</param>
    /// <returns>The number of new members for each guild.</returns>
    public static int[] GetNewMembersPerGuild(IReadOnlyList<int> currentSizes, int newMembers)
    {
        var result = new int[currentSizes.Count];
        for (var i = 0; i < newMembers && result.Length > 0; i++)
        {
            var smallest = 0;
            for (var guild = 1; guild < result.Length; guild++)
            {
                if (currentSizes[guild] + result[guild] < currentSizes[smallest] + result[smallest])
                {
                    smallest = guild;
                }
            }

            result[smallest]++;
        }

        return result;
    }
}
