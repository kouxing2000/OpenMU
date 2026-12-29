// -----------------------------------------------------------------------
// <copyright file="RandomExcellentOptions.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;

using MUnique.OpenMU.DataModel.Configuration.Items;

/// <summary>
/// Selects the excellent options which an item gets from a jewel, or from a merchant who doesn't tell them before.
/// </summary>
internal static class RandomExcellentOptions
{
    private const int MaximumOptionCount = 3;

    /// <summary>
    /// The chances of one, two and three options, in percent.
    /// </summary>
    private static readonly int[] OptionCountChances = [50, 35, 15];

    /// <summary>
    /// Gets the excellent options which the item can have.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The excellent options which the item can have.</returns>
    public static IList<IncreasableItemOption> GetPossibleOptions(Item item)
    {
        return item.Definition!.PossibleItemOptions
            .SelectMany(definition => definition.PossibleOptions)
            .Where(option => option.OptionType == ItemOptionTypes.Excellent)
            .ToList();
    }

    /// <summary>
    /// Selects one to three different options. More of them are less probable.
    /// </summary>
    /// <param name="possibleOptions">The possible options.</param>
    /// <returns>The selected options.</returns>
    public static IList<IncreasableItemOption> Select(IEnumerable<IncreasableItemOption> possibleOptions)
    {
        var remainingOptions = possibleOptions.ToList();
        var count = SelectCount(1, MaximumOptionCount, Rand.GetRandomizer());
        var result = new List<IncreasableItemOption>(count);
        while (result.Count < count && remainingOptions.SelectRandom() is { } option)
        {
            remainingOptions.Remove(option);
            result.Add(option);
        }

        return result;
    }

    /// <summary>
    /// Selects the number of options. A higher number is less probable, but not above three options.
    /// </summary>
    /// <param name="minimum">The minimum number.</param>
    /// <param name="maximum">The maximum number.</param>
    /// <param name="randomizer">The randomizer.</param>
    /// <returns>The number of options.</returns>
    public static int SelectCount(int minimum, int maximum, IRandomizer randomizer)
    {
        var counts = Enumerable.Range(minimum, Math.Max(0, maximum - minimum) + 1).ToList();
        return counts.SelectWeightedRandom(counts.Select(count => OptionCountChances[Math.Clamp(count, 1, OptionCountChances.Length) - 1]), randomizer);
    }
}
