// <copyright file="BotSelfDefensePlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Notes when a (human) player attacks a server-side bot, so the bot's combat AI can defend itself.
/// Without this, a bot placidly keeps farming monsters while a player kills it - the most obviously
/// bot-like behavior an observer can trigger. The actual counter-attack happens in the offline
/// <see cref="CombatHandler"/>, which prioritizes a recent aggressor over its monster targets.
/// The bots in the party of a player also help against the members of rival guilds: against everyone the
/// player attacks, and against everyone who attacks a member of the party.
/// </summary>
[PlugIn]
[Display(Name = nameof(MUnique.OpenMU.GameLogic.Properties.PlugInResources.BotSelfDefensePlugIn_Name), Description = nameof(MUnique.OpenMU.GameLogic.Properties.PlugInResources.BotSelfDefensePlugIn_Description), ResourceType = typeof(MUnique.OpenMU.GameLogic.Properties.PlugInResources))]
[Guid("7E2B9C41-5A8D-4F36-B190-3D6E84C7F215")]
public class BotSelfDefensePlugIn : IAttackableGotHitPlugIn, IPlayerKillPenaltyExemptionPlugIn
{
    /// <summary>
    /// How long a bot which helps its party sticks to an opponent.
    /// </summary>
    private static readonly TimeSpan OpponentMemory = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public void CheckExemption(Player attacker, Player defender, PlayerKillPenaltyExemptionArgs eventArgs)
    {
        // A bot without a guild fights at the side of the player who leads it, e.g. a companion.
        if ((attacker.GuildStatus is null || defender.GuildStatus is null)
            && BotPvpRules.AreRivals(attacker, defender))
        {
            eventArgs.IsExempted = true;
        }
    }

    /// <inheritdoc />
    public ValueTask AttackableGotHitAsync(IAttackable attackable, IAttacker attacker, HitInfo hitInfo)
    {
        if (attackable is Player target
            && attacker.GetResponsiblePlayer() is { } responsible
            && !ReferenceEquals(target, responsible)
            && BotFight.IsApplicable(target, responsible)
            && !BotFight.RegisterHit(target, responsible, DateTime.UtcNow))
        {
            // Enough bots fight against the player already.
            return ValueTask.CompletedTask;
        }

        if (attackable is OfflinePlayer bot
            && bot.Account?.IsBot == true
            && bot.CurrentMiniGame is null // event fights (Chaos Castle) and wars leave no grudge outside
            && attacker is Player aggressor
            && aggressor is not OfflinePlayer
            && !ReferenceEquals(aggressor, attackable)
            && !BotWarRules.AreOpponents(bot, aggressor))
        {
            bot.RegisterAggressor(aggressor);
        }

        if (attackable is Player defender && attacker.GetResponsiblePlayer() is { } opponent && !ReferenceEquals(opponent, defender))
        {
            CallTeamForHelp(defender, opponent, false);
            if (opponent is not OfflinePlayer)
            {
                CallTeamForHelp(opponent, defender, true);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Lets the bots in the party of a player fight against the opponent of one of its members. They attack whom the
    /// player attacks. Otherwise, they stick to the opponent which they already have.
    /// </summary>
    private static void CallTeamForHelp(Player member, Player opponent, bool isAttackOfPlayer)
    {
        if (member.Party is not { } party
            || ReferenceEquals(party, opponent.Party)
            || member.CurrentMiniGame is not null
            || BotWarRules.AreOpponents(member, opponent)
            || !party.PartyList.Any(other => other is Player and not OfflinePlayer))
        {
            return;
        }

        foreach (var bot in party.PartyList.OfType<OfflinePlayer>())
        {
            if (bot.Account?.IsBot != true
                || !ReferenceEquals(bot.CurrentMap, opponent.CurrentMap)
                || !BotPvpRules.AreRivals(bot, opponent))
            {
                continue;
            }

            if (isAttackOfPlayer
                || bot.RecentAggressor is not { } current
                || !ReferenceEquals(bot.CurrentMap, current.CurrentMap)
                || !bot.WasHitRecentlyBy(current, OpponentMemory))
            {
                bot.RegisterAggressor(opponent);
            }
        }
    }
}
