// <copyright file="CharacterClassNames.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Collections.Frozen;
using System.Globalization;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// The names under which the classes are known in chat commands, in all available languages. A name stands for the
/// class and the ones after it, e.g. "knight" for the Dark Knight, the Blade Knight and the Blade Master.
/// </summary>
internal static class CharacterClassNames
{
    private static readonly (string ResourceKey, byte Line)[] Classes =
    [
        (nameof(PlayerMessage.ClassName_DarkWizard), BotClassNumbers.DarkWizardNumber),
        (nameof(PlayerMessage.ClassName_DarkKnight), BotClassNumbers.DarkKnightNumber),
        (nameof(PlayerMessage.ClassName_FairyElf), BotClassNumbers.FairyElfNumber),
        (nameof(PlayerMessage.ClassName_MagicGladiator), BotClassNumbers.MagicGladiatorNumber),
        (nameof(PlayerMessage.ClassName_DarkLord), BotClassNumbers.DarkLordNumber),
        (nameof(PlayerMessage.ClassName_Summoner), BotClassNumbers.SummonerNumber),
        (nameof(PlayerMessage.ClassName_RageFighter), BotClassNumbers.RageFighterNumber),
    ];

    private static readonly FrozenDictionary<string, byte> Lines = CreateLines();

    private static readonly FrozenSet<string> PureSupporterNames = GetNamesOfAllLanguages(nameof(PlayerMessage.ClassName_PureSupporter)).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Finds the class by one of its names.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The number of the first class of the line, see <see cref="BotBuild.GetLine"/>, or <see langword="null"/>, if the name is unknown.</returns>
    public static byte? Find(string name) => Lines.TryGetValue(name, out var line) ? line : null;

    /// <summary>
    /// Determines whether the name stands for the elves who spend nearly all of their points for energy.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/>, if it does. Then, it isn't the name of a class.</returns>
    public static bool IsPureSupporter(string name) => PureSupporterNames.Contains(name);

    /// <summary>
    /// Gets one name of each class, and of the elves who spend nearly all of their points for energy.
    /// </summary>
    /// <param name="culture">The language of the names.</param>
    /// <returns>The names.</returns>
    public static IEnumerable<string> GetAll(CultureInfo culture)
        => Classes.Select(entry => entry.ResourceKey).Append(nameof(PlayerMessage.ClassName_PureSupporter)).Select(resourceKey => GetNames(resourceKey, culture).First());

    private static FrozenDictionary<string, byte> CreateLines()
    {
        var result = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        foreach (var (resourceKey, line) in Classes)
        {
            foreach (var name in GetNamesOfAllLanguages(resourceKey))
            {
                // Languages can share a name.
                result.TryAdd(name, line);
            }
        }

        return result.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> GetNamesOfAllLanguages(string resourceKey)
        => CultureHelper.GetAvailableCultures<PlayerMessage>().SelectMany(culture => GetNames(resourceKey, culture));

    private static string[] GetNames(string resourceKey, CultureInfo culture)
        => PlayerMessage.ResourceManager.GetString(resourceKey, culture)?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
}
