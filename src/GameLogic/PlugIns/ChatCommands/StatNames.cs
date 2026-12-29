// <copyright file="StatNames.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Collections.Frozen;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// The names under which the stats are known in chat commands: the abbreviations, e.g. "str", and the
/// names in all available languages. The language of the player doesn't matter, because none of the names
/// has a different meaning in another language.
/// </summary>
internal static class StatNames
{
    private static readonly FrozenDictionary<string, AttributeDefinition> Attributes = CreateAttributes();

    /// <summary>
    /// Finds the stat attribute by its abbreviation or name.
    /// </summary>
    /// <param name="name">The abbreviation or name of the stat.</param>
    /// <returns>The stat attribute, or <see langword="null"/>, if the name is unknown.</returns>
    public static AttributeDefinition? Find(string? name)
    {
        return name is null ? null : Attributes.GetValueOrDefault(name);
    }

    private static FrozenDictionary<string, AttributeDefinition> CreateAttributes()
    {
        (string Abbreviation, string ResourceKey, AttributeDefinition Attribute)[] stats =
        [
            ("str", nameof(PlayerMessage.StatName_Strength), Stats.BaseStrength),
            ("agi", nameof(PlayerMessage.StatName_Agility), Stats.BaseAgility),
            ("vit", nameof(PlayerMessage.StatName_Vitality), Stats.BaseVitality),
            ("ene", nameof(PlayerMessage.StatName_Energy), Stats.BaseEnergy),
            ("cmd", nameof(PlayerMessage.StatName_Leadership), Stats.BaseLeadership),
        ];

        var result = new Dictionary<string, AttributeDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var (abbreviation, resourceKey, attribute) in stats)
        {
            result.Add(abbreviation, attribute);
            foreach (var culture in CultureHelper.GetAvailableCultures<PlayerMessage>())
            {
                // Languages can share a name, or have none of their own.
                if (PlayerMessage.ResourceManager.GetString(resourceKey, culture) is { } name)
                {
                    result.TryAdd(name, attribute);
                }
            }
        }

        return result.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
