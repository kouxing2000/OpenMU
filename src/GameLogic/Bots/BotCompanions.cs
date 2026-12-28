// <copyright file="BotCompanions.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;

/// <summary>
/// The companions: bots which are there for the teams of the players. Each of their accounts has one character for
/// each stage of the levels, also for the low ones, which the other bots leave behind quickly. They only gain
/// experience together with a player, so they keep their level until somebody takes them along.
/// </summary>
internal static class BotCompanions
{
    /// <summary>
    /// The number of companions which should be ready per stage, unless it's configured differently.
    /// </summary>
    public const int DefaultCompanionsPerStage = 25;

    /// <summary>
    /// The levels of the companions of a stage are spread over this many sections of the same size, so that a player
    /// finds some with a similar level.
    /// </summary>
    public const int SectionsPerStage = 5;

    /// <summary>
    /// New companions replace the ones which grew together with a player. There are at most this many times
    /// as many as needed, so that their number doesn't grow forever.
    /// </summary>
    private const int MaximumSurplusFactor = 2;

    private const string LoginPrefix = "mate";

    /// <summary>
    /// The highest level of each stage. The slot of a character in its account is the index of its stage.
    /// </summary>
    private static readonly int[] StageEnds = [50, 100, 200, 300, 400];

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
        => player.Account is { IsBot: true, LoginName: { } loginName } && IsCompanion(loginName);

    /// <summary>
    /// Determines whether the account of a bot is one of companions.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c>, if it is; otherwise, <c>false</c>.</returns>
    public static bool IsCompanion(string loginName) => loginName.StartsWith(LoginPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Gets the stages of the levels.
    /// </summary>
    /// <param name="maximumLevel">The highest level for which there should be companions.</param>
    /// <returns>The lowest and highest level of each stage.</returns>
    public static IReadOnlyList<(int MinimumLevel, int MaximumLevel)> GetStages(int maximumLevel)
        => StageEnds
            .Select((end, index) => (MinimumLevel: GetMinimumLevel(index), MaximumLevel: Math.Min(end, maximumLevel)))
            .Where(stage => stage.MinimumLevel <= stage.MaximumLevel)
            .ToList();

    /// <summary>
    /// Determines whether the characters of an account belong to different stages. As they only grow, each
    /// of them has at least the lowest level of its stage. Accounts of another structure don't count.
    /// </summary>
    /// <param name="characters">The slot and the level of the characters of the account.</param>
    /// <returns><c>true</c>, if there is one character per stage.</returns>
    public static bool HasStages(IEnumerable<(byte Slot, int Level)> characters)
        => characters.All(character => character.Slot < StageEnds.Length && character.Level >= GetMinimumLevel(character.Slot));

    /// <summary>
    /// Gets the number of missing companions of each stage.
    /// </summary>
    /// <param name="maximumLevel">The highest level for which there should be companions.</param>
    /// <param name="companionsPerStage">The number of companions which should be ready per stage.</param>
    /// <param name="levels">The levels of the existing companions, of the accounts which have stages.</param>
    /// <param name="regularsCount">The number of other companions, which belong to the regular team of a character. They need a replacement.</param>
    /// <returns>The number of missing companions, in the order of <see cref="GetStages"/>.</returns>
    public static IReadOnlyList<int> GetMissing(int maximumLevel, int companionsPerStage, IReadOnlyCollection<int> levels, int regularsCount = 0)
    {
        var stages = GetStages(maximumLevel);
        var free = Math.Max(0, (stages.Count * companionsPerStage * MaximumSurplusFactor) - levels.Count - regularsCount);
        var result = new List<int>();
        foreach (var (minimum, maximum) in stages)
        {
            var missing = Math.Clamp(companionsPerStage - levels.Count(level => level >= minimum && level <= maximum), 0, free);
            result.Add(missing);
            free -= missing;
        }

        return result;
    }

    /// <summary>
    /// Finds the section of the stage with the fewest companions.
    /// </summary>
    /// <param name="stage">The stage.</param>
    /// <param name="levels">The levels of the existing companions.</param>
    /// <returns>The lowest and highest level of the section.</returns>
    public static (int MinimumLevel, int MaximumLevel) FindEmptiestSection((int MinimumLevel, int MaximumLevel) stage, IReadOnlyCollection<int> levels)
    {
        var levelCount = stage.MaximumLevel - stage.MinimumLevel + 1;
        var sectionCount = Math.Min(SectionsPerStage, levelCount);
        return Enumerable.Range(0, sectionCount)
            .Select(index => (
                MinimumLevel: stage.MinimumLevel + (levelCount * index / sectionCount),
                MaximumLevel: stage.MinimumLevel + (levelCount * (index + 1) / sectionCount) - 1))
            .MinBy(section => levels.Count(level => level >= section.MinimumLevel && level <= section.MaximumLevel));
    }

    /// <summary>
    /// Draws the class of a new companion. The characters of an account are as different as possible, and those with
    /// a similar level, too. One of the latter is an elf who heals. She has nothing in common with an elf who shoots,
    /// so an account may have both.
    /// </summary>
    /// <param name="creatableClasses">The classes with which a character can be created.</param>
    /// <param name="account">The classes and names of the other characters of the account.</param>
    /// <param name="others">The classes and names of the existing companions with a similar level.</param>
    /// <returns>The class, and whether the companion should be a healer.</returns>
    public static (CharacterClass Class, bool IsHealer) DrawClass(
        IReadOnlyCollection<CharacterClass> creatableClasses,
        IReadOnlyCollection<(CharacterClass? Class, string Name)> account,
        IReadOnlyCollection<(CharacterClass? Class, string Name)> others)
    {
        if (creatableClasses.FirstOrDefault(BotBuild.IsElf) is { } elf
            && !account.Concat(others).Any(other => BotBuild.IsSupportElf(other.Class, other.Name)))
        {
            return (elf, true);
        }

        return creatableClasses
            .OrderBy(candidate => CountSame(account, candidate))
            .ThenBy(candidate => CountSame(others, candidate))
            .ThenBy(_ => Rand.NextInt(0, int.MaxValue))
            .Select(candidate => (candidate, false))
            .First();

        static int CountSame(IEnumerable<(CharacterClass? Class, string Name)> characters, CharacterClass candidate)
            => characters.Count(other => IsSameLine(candidate, other.Class) && !BotBuild.IsSupportElf(other.Class, other.Name));
    }

    private static int GetMinimumLevel(int stage) => stage == 0 ? 1 : StageEnds[stage - 1] + 1;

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
