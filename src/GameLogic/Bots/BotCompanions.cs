// <copyright file="BotCompanions.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;

/// <summary>
/// The companions: bots which are there for the teams of the players. A few of them are kept ready for each
/// range of levels, also for the low ones, which the other bots leave behind quickly. They only gain experience
/// together with a player, so they keep their level until somebody takes them along.
/// </summary>
internal static class BotCompanions
{
    /// <summary>
    /// The number of levels which belong to the same range.
    /// </summary>
    public const int LevelsPerRange = 20;

    /// <summary>
    /// The number of companions which should be ready per range of levels.
    /// </summary>
    public const int CompanionsPerRange = 5;

    /// <summary>
    /// New companions replace the ones which grew together with a player. There are at most this many times
    /// as many as needed, so that their number doesn't grow forever.
    /// </summary>
    private const int MaximumSurplusFactor = 2;

    private const string LoginPrefix = "mate";

    /// <summary>
    /// Gets the login name of an account of companions.
    /// </summary>
    /// <param name="index">The one-based index of the account.</param>
    /// <returns>The login name.</returns>
    public static string GetLoginName(int index) => $"{LoginPrefix}{index:D4}";

    /// <summary>
    /// Determines whether the player is a companion.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the player is a companion; otherwise, <c>false</c>.</returns>
    public static bool IsCompanion(Player player)
        => player.Account is { IsBot: true, LoginName: { } loginName } && loginName.StartsWith(LoginPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Gets the ranges of levels for which companions are missing.
    /// </summary>
    /// <param name="maximumLevel">The highest level for which there should be companions.</param>
    /// <param name="levels">The levels of the existing companions.</param>
    /// <returns>The lowest and highest level of each range, and the number of missing companions.</returns>
    public static IReadOnlyList<(int MinimumLevel, int MaximumLevel, int Count)> GetMissing(int maximumLevel, IReadOnlyCollection<int> levels)
    {
        var rangeCount = (maximumLevel + LevelsPerRange - 1) / LevelsPerRange;
        var free = (rangeCount * CompanionsPerRange * MaximumSurplusFactor) - levels.Count;
        var result = new List<(int MinimumLevel, int MaximumLevel, int Count)>();
        for (var range = 0; range < rangeCount && free > 0; range++)
        {
            var minimum = (range * LevelsPerRange) + 1;
            var maximum = Math.Min(minimum + LevelsPerRange - 1, maximumLevel);
            var missing = Math.Min(CompanionsPerRange - levels.Count(level => level >= minimum && level <= maximum), free);
            if (missing > 0)
            {
                result.Add((minimum, maximum, missing));
                free -= missing;
            }
        }

        return result;
    }

    /// <summary>
    /// Draws the classes of new companions, so that those of the same range are as different as possible and one
    /// of them is an elf who heals.
    /// </summary>
    /// <param name="creatableClasses">The classes with which a character can be created.</param>
    /// <param name="others">The classes and names of the existing companions of the range.</param>
    /// <param name="count">The number of new companions.</param>
    /// <returns>The classes, and whether the companion should be a healer.</returns>
    public static IReadOnlyList<(CharacterClass Class, bool IsHealer)> DrawClasses(IReadOnlyCollection<CharacterClass> creatableClasses, IReadOnlyCollection<(CharacterClass? Class, string Name)> others, int count)
    {
        var result = new List<(CharacterClass Class, bool IsHealer)>();
        if (creatableClasses.FirstOrDefault(BotBuild.IsElf) is { } elf
            && !others.Any(other => BotBuild.IsSupportElf(other.Class, other.Name)))
        {
            result.Add((elf, true));
        }

        while (result.Count < count)
        {
            var next = creatableClasses
                .OrderBy(candidate => others.Count(other => IsSameLine(candidate, other.Class)) + result.Count(drawn => drawn.Class == candidate))
                .ThenBy(_ => Rand.NextInt(0, int.MaxValue))
                .First();
            result.Add((next, false));
        }

        return result.Take(count).ToList();
    }

    private static bool IsSameLine(CharacterClass firstGeneration, CharacterClass? characterClass)
    {
        for (var generation = firstGeneration; generation is not null; generation = generation.NextGenerationClass)
        {
            if (generation == characterClass)
            {
                return true;
            }
        }

        return false;
    }
}
