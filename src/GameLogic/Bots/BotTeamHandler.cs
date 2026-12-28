// <copyright file="BotTeamHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Bots.Teammates;
using MUnique.OpenMU.GameLogic.MuHelper;
using MUnique.OpenMU.GameLogic.Offline;
using Nito.AsyncEx;

/// <summary>
/// Forms and dismisses the team of a player: a party with bots which follow the player everywhere, also to
/// maps and into events for which they are too weak (see <see cref="OfflinePlayer.IsTeamMember"/>).
/// </summary>
internal static class BotTeamHandler
{
    /// <summary>
    /// Two players must not get the same bot.
    /// </summary>
    private static readonly AsyncLock Lock = new();

    /// <summary>
    /// Fills the party of the player with bots. The ones which already are in the party become members of the
    /// team, too.
    /// </summary>
    /// <param name="leader">The player who leads the team.</param>
    /// <param name="count">The wanted number of bots, or <c>null</c> to fill the party.</param>
    /// <param name="onlyRegulars">If set to <c>true</c>, only the regular team comes back (see <see cref="BotRegularTeam"/>), and the other bots of the party stay as they are.</param>
    /// <returns>The result.</returns>
    public static async ValueTask<BotTeamResult> FormAsync(Player leader, int? count, bool onlyRegulars = false)
    {
        if (!leader.IsAlive
            || leader.PlayerState.CurrentState != PlayerState.EnteredWorld
            || leader.CurrentMiniGame is not null)
        {
            return new BotTeamResult(BotTeamStatus.PlayerIsBusy, []);
        }

        using var asyncLock = await Lock.LockAsync().ConfigureAwait(false);
        if (leader.Party is { } ownParty && !Equals(ownParty.PartyMaster, leader))
        {
            return new BotTeamResult(BotTeamStatus.PlayerIsNotPartyMaster, []);
        }

        var gameContext = leader.GameContext;
        var members = leader.Party?.PartyList.OfType<Player>().ToList() ?? [leader];
        var team = members.OfType<OfflinePlayer>().Where(IsBot).ToList();
        var freePlaces = gameContext.Configuration.MaximumPartySize - (leader.Party?.PartyList.Count ?? 1);
        if (freePlaces <= 0 && team.Count == 0)
        {
            return new BotTeamResult(BotTeamStatus.PartyIsFull, []);
        }

        foreach (var bot in team.Where(bot => !onlyRegulars || bot.RegularLeaderName == leader.Name))
        {
            bot.IsTeamMember = true;
        }

        var joined = new List<OfflinePlayer>();
        var wanted = Math.Clamp((count ?? int.MaxValue) - team.Count, 0, Math.Max(freePlaces, 0));
        if (wanted > 0)
        {
            // The regular team comes first. The regulars of other characters stay with them.
            var camps = BotCamps.Get(gameContext);
            var population = BotPopulation.Get(gameContext);
            var bots = (await BotGuildFounder.GetBotsAsync(gameContext).ConfigureAwait(false))
                .Where(BotPartyHandler.IsAvailable)
                .Select(bot => BotCandidate.Create(bot, camps))
                .ToList();
            if (population is not null)
            {
                bots.AddRange(await population.GetAbsentCandidatesAsync().ConfigureAwait(false));
            }

            var picked = BotTeamPicker.Pick(leader, members, [], bots.Where(bot => bot.RegularLeaderName == leader.Name), camps, wanted);
            if (!onlyRegulars)
            {
                picked.AddRange(BotTeamPicker.Pick(leader, members, picked, bots.Where(bot => bot.RegularLeaderName is null && bot.FormerRegularLeaderName != leader.Name), camps, wanted - picked.Count));
            }

            foreach (var candidate in picked)
            {
                var bot = candidate.Bot;
                if (candidate.Entry is { } entry && population is not null)
                {
                    bot = await population.BringToAsync(entry, leader).ConfigureAwait(false);
                }

                if (bot is not null && await JoinAsync(leader, bot).ConfigureAwait(false))
                {
                    team.Add(bot);
                    joined.Add(bot);
                }
            }
        }

        if (team.Count == 0)
        {
            return new BotTeamResult(BotTeamStatus.NobodyIsFree, []);
        }

        if (joined.Count > 0 || !onlyRegulars)
        {
            leader.Logger.LogInformation("Team of '{Player}': {Members}.", leader.Name, string.Join(", ", team.Select(bot => $"{bot.Name} ({bot.Level})")));
        }

        return new BotTeamResult(BotTeamStatus.Success, team)
        {
            Joined = joined,
            NewRegulars = onlyRegulars ? [] : await BotRegularTeam.AddAsync(leader, team).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Sends the bots of the party away.
    /// </summary>
    /// <param name="leader">The player who leads the team.</param>
    /// <returns><c>true</c>, if there was a team.</returns>
    public static async ValueTask<bool> DismissAsync(Player leader)
    {
        using var asyncLock = await Lock.LockAsync().ConfigureAwait(false);
        if (leader.Party is not { } party || !Equals(party.PartyMaster, leader))
        {
            return false;
        }

        var team = party.PartyList.OfType<OfflinePlayer>().Where(bot => IsBot(bot) && bot.IsTeamMember).ToList();
        foreach (var bot in team)
        {
            bot.IsTeamMember = false;
            await party.KickMySelfAsync(bot).ConfigureAwait(false);
        }

        return team.Count > 0;
    }

    private static bool IsBot(OfflinePlayer player) => player.Account?.IsBot == true;

    private static async ValueTask<bool> JoinAsync(Player leader, OfflinePlayer bot)
    {
        await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
        if (bot.Party is not null)
        {
            return false;
        }

        if (leader.Party is null)
        {
            await leader.GameContext.PartyManager.CreateParty().AddAsync(leader).ConfigureAwait(false);
        }

        bot.IsTeamMember = true;
        if (leader.Party is { } party && await party.AddAsync(bot).ConfigureAwait(false))
        {
            // The others don't greet every time the team comes back, but a friend does.
            AiTeammatePlugIn.Get(leader.GameContext)?.BotJoinedParty(bot, leader);
            return true;
        }

        bot.IsTeamMember = false;
        return false;
    }
}
