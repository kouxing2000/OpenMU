// <copyright file="BotGuestPicker.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// Chooses the bots which a player meets on a map (see <see cref="BotPopulation"/>): those who left the game
/// there come first, then others for whom the map is worth a visit. Nobody comes who is much stronger than
/// the player, and rivals and others take turns.
/// </summary>
internal static class BotGuestPicker
{
    /// <summary>
    /// The highest level at which a map is worth a visit, as multiple of the level of its strongest monster.
    /// </summary>
    private const int LevelsPerMonsterLevel = 4;

    /// <summary>
    /// The level step is the level of the player divided by this number.
    /// </summary>
    private const int LevelStepDivisor = 5;

    private const int MinimumLevelStep = 3;

    private const int MaximumLevelStep = 30;

    /// <summary>
    /// By how many level steps the level of a bot from elsewhere may differ.
    /// </summary>
    private const int MaximumVisitorSteps = 3;

    /// <summary>
    /// By how many levels a bot which is at home here may be stronger than the player, at least.
    /// </summary>
    private const int ToleratedLevels = 30;

    /// <summary>
    /// Bots from elsewhere come later, as if their level differed by this number of steps.
    /// </summary>
    private const double VisitorPenalty = 2;

    /// <summary>
    /// Picks the bots.
    /// </summary>
    /// <param name="absentBots">The bots which aren't in the game, with the camp of their guild.</param>
    /// <param name="place">The place of the player.</param>
    /// <param name="level">The level of the player.</param>
    /// <param name="ownCamp">The camp of the player.</param>
    /// <param name="presentRivals">The number of bots of the other camp which already are there.</param>
    /// <param name="presentOthers">The number of the other bots which already are there.</param>
    /// <param name="count">The wanted number of bots.</param>
    /// <returns>The picked bots.</returns>
    public static List<BotRosterEntry> Pick(
        IEnumerable<(BotRosterEntry Entry, BotCamp? Camp)> absentBots,
        BotPlace place,
        int level,
        BotCamp ownCamp,
        int presentRivals,
        int presentOthers,
        int count)
    {
        var highestLevel = LevelsPerMonsterLevel * place.GetHighestMonsterLevel();
        var suitableLevel = Math.Min(level, highestLevel);
        var levelStep = (double)Math.Clamp(suitableLevel / LevelStepDivisor, MinimumLevelStep, MaximumLevelStep);
        var tolerance = Math.Max(ToleratedLevels, 2 * levelStep);
        var ranked = absentBots
            .Select(bot => (bot.Entry, IsRival: bot.Camp is { } camp && camp != ownCamp, IsAtHome: place.Contains(bot.Entry.MapNumber, bot.Entry.Position), Steps: Math.Abs(bot.Entry.Level - suitableLevel) / levelStep))
            .Where(bot => bot.IsAtHome ? bot.Entry.Level <= Math.Max(level, suitableLevel) + tolerance : highestLevel > 0 && bot.Steps <= MaximumVisitorSteps)
            .OrderBy(bot => bot.Steps + (bot.IsAtHome ? 0 : VisitorPenalty) + Rand.NextDouble())
            .ToLookup(bot => bot.IsRival, bot => bot.Entry);

        var rivals = new Queue<BotRosterEntry>(ranked[true]);
        var others = new Queue<BotRosterEntry>(ranked[false]);
        var picked = new List<BotRosterEntry>();
        while (picked.Count < count && rivals.Count + others.Count > 0)
        {
            var isRivalNext = others.Count == 0 || (rivals.Count > 0 && presentRivals <= presentOthers);
            if (isRivalNext)
            {
                presentRivals++;
                picked.Add(rivals.Dequeue());
            }
            else
            {
                presentOthers++;
                picked.Add(others.Dequeue());
            }
        }

        return picked;
    }
}
