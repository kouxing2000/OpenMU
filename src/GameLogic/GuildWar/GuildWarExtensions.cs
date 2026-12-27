// <copyright file="GuildWarExtensions.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.GuildWar;

/// <summary>
/// Extensions which answer how two players relate to each other in a guild war.
/// </summary>
public static class GuildWarExtensions
{
    /// <summary>
    /// Determines whether the player takes part in a started guild war.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the player takes part in a started guild war; otherwise, <c>false</c>.</returns>
    public static bool IsInStartedGuildWar(this Player player)
    {
        return player.GuildWarContext is { State: GuildWarState.Started };
    }
}
