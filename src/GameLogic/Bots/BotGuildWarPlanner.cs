// <copyright file="BotGuildWarPlanner.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The pure decision about the number of fighters in a guild war against the bots.
/// </summary>
internal static class BotGuildWarPlanner
{
    /// <summary>
    /// Determines how many fighters each side should have. Both sides get the same number, as far as
    /// there are enough bots; only a player without enough fighters meets the configured minimum.
    /// </summary>
    /// <param name="playerSideFighters">The fighters who are already on the side of the player.</param>
    /// <param name="playerSideReserve">The bots which could join the side of the player.</param>
    /// <param name="botSideFighters">The fighters who are already on the side of the bots.</param>
    /// <param name="botSideReserve">The bots which could join the side of the bots.</param>
    /// <param name="minimum">The least number of fighters on the side of the bots.</param>
    /// <param name="maximum">The highest number of fighters on each side.</param>
    /// <returns>The number of fighters for both sides.</returns>
    public static (int PlayerSide, int BotSide) GetSizes(int playerSideFighters, int playerSideReserve, int botSideFighters, int botSideReserve, int minimum, int maximum)
    {
        maximum = Math.Max(maximum, 1);
        minimum = Math.Clamp(minimum, 1, maximum);
        var playerSide = Math.Min(maximum, playerSideFighters + playerSideReserve);
        var botSide = Math.Min(Math.Clamp(playerSide, minimum, maximum), botSideFighters + botSideReserve);
        return (Math.Max(playerSideFighters, Math.Min(playerSide, Math.Max(botSide, 1))), Math.Max(botSideFighters, botSide));
    }
}
