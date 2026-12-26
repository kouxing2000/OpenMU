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
public class BotSelfDefensePlugIn : IAttackableGotHitPlugIn
{
    /// <inheritdoc />
    public ValueTask AttackableGotHitAsync(IAttackable attackable, IAttacker attacker, HitInfo hitInfo)
    {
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
            CallTeamForHelp(defender, opponent);
            if (opponent is not OfflinePlayer)
            {
                CallTeamForHelp(opponent, defender);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Lets the bots in the party of a player fight against the opponent of one of its members.
    /// </summary>
    private static void CallTeamForHelp(Player member, Player opponent)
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
            if (bot.Account?.IsBot == true
                && !ReferenceEquals(bot, member)
                && ReferenceEquals(bot.CurrentMap, opponent.CurrentMap)
                && BotPvpRules.AreRivals(bot, opponent))
            {
                bot.RegisterAggressor(opponent);
            }
        }
    }
}
