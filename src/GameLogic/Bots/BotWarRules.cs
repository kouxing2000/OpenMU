// <copyright file="BotWarRules.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// The one place which tells the bots whether they are at war, and against whom. Whatever chooses a
/// target or a way for a bot asks here instead of looking at the guild war or the castle siege itself.
/// </summary>
internal static class BotWarRules
{
    /// <summary>
    /// Determines whether the bot is at war, so that its errands and its own routine have to wait.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if the bot is at war; otherwise, <c>false</c>.</returns>
    public static bool IsAtWar(Player bot) => bot.IsInStartedGuildWar() || bot is OfflinePlayer { SiegeOrder: not null };

    /// <summary>
    /// Determines whether the bot is at war with the other player.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="other">The other player.</param>
    /// <returns><c>true</c>, if both fight against each other; otherwise, <c>false</c>.</returns>
    public static bool AreOpponents(Player bot, Player other)
        => bot.IsGuildWarOpponent(other)
           || (bot is OfflinePlayer { SiegeOrder.Siege: { } siege } && siege.AreOpponents(bot, other));

    /// <summary>
    /// Determines whether the bot can strike the other player right now, because they are opponents and
    /// the other one is alive and outside of a safezone.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="other">The other player.</param>
    /// <returns><c>true</c>, if the other player is an opponent who can be attacked; otherwise, <c>false</c>.</returns>
    public static bool IsAttackableOpponent(Player bot, Player other)
        => AreOpponents(bot, other)
           && other.IsAlive
           && !other.IsTeleporting
           && !other.IsAtSafezone();
}
