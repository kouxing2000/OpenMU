// <copyright file="CharacterStatsExtensions.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using MUnique.OpenMU.GameLogic.Attributes;

/// <summary>
/// Shows the class, the level and the stats of a character as a message.
/// </summary>
internal static class CharacterStatsExtensions
{
    /// <summary>
    /// Shows the player what class and level another player has, and how that player spent the stat points.
    /// The bonuses of the worn items are left out.
    /// </summary>
    /// <param name="player">The player who sees the message.</param>
    /// <param name="other">The other player.</param>
    public static async ValueTask ShowCharacterStatsAsync(this Player player, Player other)
    {
        if (other.Attributes is not { } attributes || other.SelectedCharacter?.CharacterClass is not { } characterClass)
        {
            return;
        }

        // Only the Dark Lord has leadership.
        var leadership = (int)attributes[Stats.BaseLeadership];
        await player.ShowLocalizedBlueMessageAsync(
            leadership > 0 ? nameof(PlayerMessage.CharacterStatsWithLeadershipFormat) : nameof(PlayerMessage.CharacterStatsFormat),
            other.Name,
            characterClass.Name.GetTranslation(player.Culture),
            (int)(attributes[Stats.Level] + attributes[Stats.MasterLevel]),
            (int)attributes[Stats.BaseStrength],
            (int)attributes[Stats.BaseAgility],
            (int)attributes[Stats.BaseVitality],
            (int)attributes[Stats.BaseEnergy],
            leadership).ConfigureAwait(false);
    }
}
