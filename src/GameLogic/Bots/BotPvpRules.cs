// <copyright file="BotPvpRules.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// The single source of truth for when a server-side bot may attack a player.
/// </summary>
/// <remarks>
/// Invariant: a bot must never escalate its own <see cref="HeroState"/>. A bot which turns outlaw
/// is a broken toy - it can be killed penalty-free forever, loses the warp command, and visibly
/// marks itself as a misbehaving AI. The game escalates the killer's hero state (see
/// <c>PlayerKillerStatePlugIn</c>) unless the victim is already an outlaw or the kill happened
/// in active self-defense, so those two cases are what this rule allows. On top of that come the kills
/// which are free by agreement: opponents of a guild war (see <see cref="BotWarRules"/>), and members of
/// a rival guild - but a bot strikes a rival only to defend itself, to help the player in its party (see
/// <see cref="BotSelfDefensePlugIn"/>) or to avenge its own death (see <see cref="BotRevengePlugIn"/>),
/// it never starts such a fight without a reason.
/// If the server doesn't allow the fight at all (see <see cref="PvpExtensions.IsPvpAllowedAgainst"/>),
/// none of them applies.
/// The bot's grudge memory (<see cref="Offline.OfflinePlayer.RecentAggressor"/>, ~5 minutes, and the
/// revenge march after a death) is deliberately longer than the game's self-defense window: the
/// grudge only decides WHOM the bot prioritizes and where it walks; whether it may actually strike
/// is decided here, per attack, against the game's own rules.
/// </remarks>
public static class BotPvpRules
{
    /// <summary>
    /// How much of the self-defense window must still remain for an attack to count as safe. The
    /// legality check runs when the attack is issued, but the kill (and with it the game's own
    /// self-defense evaluation) can land moments later - without a margin, a final blow right at
    /// the window's edge would escalate the bot's hero state after all. While the player keeps
    /// attacking, every damaging hit renews the window, so the margin never interrupts an ongoing fight.
    /// </summary>
    private static readonly TimeSpan SelfDefenseSafetyMargin = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long a bot defends itself against the hit of a rival guild member. The game keeps no
    /// self-defense state between rivals, so the bot keeps the same time on its own.
    /// </summary>
    private static readonly TimeSpan RivalSelfDefenseDuration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Determines whether the bot may legally attack the given player, i.e. without any risk of
    /// escalating the bot's own <see cref="HeroState"/>.
    /// </summary>
    /// <param name="bot">The bot (or offline player) which wants to attack.</param>
    /// <param name="target">The player it wants to attack.</param>
    /// <returns><c>true</c> if attacking is free of PK consequences; otherwise, <c>false</c>.</returns>
    public static bool IsLegalPvpTarget(Player bot, Player target)
    {
        // On a server without PvP, the attacks would be rejected, so the bot would swing at the target forever.
        if (!bot.IsPvpAllowedAgainst(target))
        {
            return false;
        }

        // A running mini game with free player killing (Chaos Castle): every fellow participant
        // but an ally is fair game - such kills never escalate the hero state (see PlayerKillerStatePlugIn), the
        // game's self-defense bookkeeping doesn't even track them. Gated on the running state, so
        // bots don't swing at players during the countdown before the event starts.
        if (!ReferenceEquals(bot, target)
            && bot.CurrentMiniGame is { AllowPlayerKilling: true, IsEventRunning: true } miniGame
            && ReferenceEquals(target.CurrentMiniGame, miniGame)
            && !miniGame.AreAllies(bot, target))
        {
            return true;
        }

        // Before the start and after the end of such an event, its participants leave each other alone.
        if (bot.CurrentMiniGame is { AllowPlayerKilling: true, IsEventRunning: false } waiting
            && ReferenceEquals(target.CurrentMiniGame, waiting))
        {
            return false;
        }

        // Opponents of a guild war - such kills only count for the score of the war.
        if (BotWarRules.AreOpponents(bot, target))
        {
            return true;
        }

        // A bot forgives the members of its own party, e.g. the player of its team who hit it by mistake.
        if (bot.Party is { } party && ReferenceEquals(party, target.Party))
        {
            return false;
        }

        // The fights in the open world can be switched off. The attack would have no effect then.
        if (!PvpSwitchPlugIn.IsFightAllowed(bot, target))
        {
            return false;
        }

        // Outlaws are fair game for everyone - killing them never escalates the killer's state.
        if (target.SelectedCharacter?.State >= HeroState.PlayerKiller1stStage)
        {
            return true;
        }

        // Attacks which are exempted from the player killer penalty, e.g. between the members of
        // different gens in a battle zone.
        if (!ReferenceEquals(bot, target) && bot.IsExemptedFromPlayerKillPenalty(target))
        {
            return true;
        }

        // Active self-defense: the target attacked this bot recently (SelfDefenseState is keyed
        // (attacker, defender) and renewed on every damaging hit by the SelfDefensePlugIn).
        if (bot.GameContext.SelfDefenseState.TryGetValue((target, bot), out var timeout)
            && timeout > DateTime.UtcNow.Add(SelfDefenseSafetyMargin))
        {
            return true;
        }

        return bot is OfflinePlayer offlinePlayer
               && offlinePlayer.WasHitRecentlyBy(target, RivalSelfDefenseDuration)
               && AreRivals(bot, target);
    }

    /// <summary>
    /// Determines whether both are members of guilds which are rivals, so that a kill has no consequences. A bot
    /// without a guild belongs to the side of the player in its party.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="target">The other player.</param>
    /// <returns><c>true</c>, if they are rivals; otherwise, <c>false</c>.</returns>
    internal static bool AreRivals(Player bot, Player target)
        => bot.GameContext is IGameServerContext gameContext
           && GetGuildOfSide(bot) is { } ownGuild
           && GetGuildOfSide(target) is { } targetGuild
           && gameContext.AreGuildsRival(ownGuild.GuildId, targetGuild.GuildId);

    private static GuildMemberStatus? GetGuildOfSide(Player player)
        => player.GuildStatus
           ?? (player is OfflinePlayer
               ? player.Party?.PartyList.OfType<Player>().FirstOrDefault(member => member is not OfflinePlayer)?.GuildStatus
               : null);
}
