// <copyright file="TeammateTexts.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Globalization;

/// <summary>
/// The texts for the brain, in the language of the player.
/// </summary>
internal static class TeammateTexts
{
    private const int PersonalityCount = 6;

    /// <summary>
    /// Gets a text of the <see cref="PlugInResources"/>.
    /// </summary>
    /// <param name="name">The name of the resource.</param>
    /// <param name="culture">The culture of the player.</param>
    /// <param name="arguments">The arguments of the format.</param>
    /// <returns>The text.</returns>
    public static string Get(string name, CultureInfo culture, params object?[] arguments)
    {
        var text = PlugInResources.ResourceManager.GetString(name, culture) ?? name;
        return arguments.Length == 0 ? text : string.Format(culture, text, arguments);
    }

    /// <summary>
    /// Gets the instructions for the language model.
    /// </summary>
    /// <param name="situation">The situation.</param>
    /// <param name="personality">The configured personality; if it's empty, it follows from the name of the teammate.</param>
    /// <param name="culture">The culture of the player.</param>
    /// <returns>The instructions.</returns>
    public static string GetInstructions(TeammateSituation situation, string personality, CultureInfo culture)
    {
        if (situation.Memory.Background is not null)
        {
            // Who it is says more than a personality which only follows from its name.
            personality = $"{personality} {Get(nameof(PlugInResources.AiTeammate_Background), culture, situation.Friend.Name, situation.Me.Name)}".Trim();
        }
        else if (string.IsNullOrWhiteSpace(personality))
        {
            var number = 1 + (situation.Me.Name.Aggregate(0, (sum, character) => sum + character) % PersonalityCount);
            personality = Get($"AiTeammate_Personality{number}", culture);
        }

        return Get(
            nameof(PlugInResources.AiTeammate_Instructions),
            culture,
            situation.Me.Name,
            situation.Me.Class,
            situation.Friend.Name,
            personality,
            situation.Limits.MaximumCharacters,
            culture.NativeName);
    }
}
