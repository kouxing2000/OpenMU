// <copyright file="BotChoices.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using MUnique.OpenMU.DataModel.Configuration.Items;

/// <summary>
/// What a bot decided differently than its name would (see <see cref="BotStyle"/> and <see cref="BotBuild"/>), because
/// a player talked it into it. A value which is <c>null</c> still follows from the name.
/// </summary>
/// <remarks>
/// The choices only change what the bot wants. How it gets there - the points of its next levels, the money it has,
/// what it may wear - is the same as for every other bot.
/// </remarks>
internal sealed record BotChoices
{
    private static readonly BotChoices None = new();

    private static readonly ConcurrentDictionary<string, BotChoices> ChoicesByName = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets which of the two kinds of builds of its class it follows, see <see cref="BotBuild.GetVariant"/>.
    /// </summary>
    public int? BuildKind { get; init; }

    /// <summary>
    /// Gets which build of this kind it follows, see <see cref="BotProgression.GetBuilds"/>.
    /// </summary>
    public int? Build { get; init; }

    /// <summary>
    /// Gets a value indicating whether it fights with two weapons, or with a weapon and a shield.
    /// </summary>
    public bool? TwoWeapons { get; init; }

    /// <summary>
    /// Gets how it combines its armor.
    /// </summary>
    public BotOutfitStyle? Outfit { get; init; }

    /// <summary>
    /// Gets the number of the armor set which it prefers to others which are about equally good, see
    /// <see cref="ItemDefinition.Number"/>.
    /// </summary>
    public short? FavoriteSet { get; init; }

    /// <summary>
    /// Gets the identifier of the attribute which its rings and its pendant should increase.
    /// </summary>
    public Guid? JewelryAttribute { get; init; }

    /// <summary>
    /// Gets the choices of a bot.
    /// </summary>
    /// <param name="characterName">The character name of the bot.</param>
    /// <returns>The choices.</returns>
    public static BotChoices Get(string characterName) => ChoicesByName.GetValueOrDefault(characterName, None);

    /// <summary>
    /// Sets the choices of a bot.
    /// </summary>
    /// <param name="characterName">The character name of the bot.</param>
    /// <param name="choices">The choices; <c>null</c>, if everything should follow from its name again.</param>
    public static void Set(string characterName, BotChoices? choices)
    {
        if (choices is null || choices == None)
        {
            ChoicesByName.TryRemove(characterName, out _);
        }
        else
        {
            ChoicesByName[characterName] = choices;
        }
    }
}
