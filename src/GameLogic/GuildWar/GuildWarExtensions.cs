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

    /// <summary>
    /// Determines whether both players fight against each other in the same started guild war.
    /// </summary>
    /// <remarks>
    /// Each team of a war has its own <see cref="GuildWarContext"/>. What the opponents have in common
    /// is the <see cref="GuildWarScore"/>.
    /// </remarks>
    /// <param name="player">The player.</param>
    /// <param name="other">The other player.</param>
    /// <returns><c>true</c>, if both players are opponents in a started guild war; otherwise, <c>false</c>.</returns>
    public static bool IsGuildWarOpponent(this Player player, Player other)
    {
        return player.GuildWarContext is { State: GuildWarState.Started } context
               && other.GuildWarContext is { State: GuildWarState.Started } otherContext
               && ReferenceEquals(context.Score, otherContext.Score)
               && context.Team != otherContext.Team;
    }
}
