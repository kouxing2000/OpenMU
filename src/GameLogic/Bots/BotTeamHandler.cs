// <copyright file="BotTeamHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Bots.Teammates;
using MUnique.OpenMU.GameLogic.MuHelper;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Messenger;
using Nito.AsyncEx;

/// <summary>
/// Forms and dismisses the team of a player: a party with bots which follow the player everywhere, also to
/// maps and into events for which they are too weak (see <see cref="OfflinePlayer.IsTeamMember"/>).
/// </summary>
internal static class BotTeamHandler
{
    /// <summary>
    /// How many bots are asked to come instead of the one which leaves, until one of them comes.
    /// </summary>
    private const int MaximumSwapAttempts = 3;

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
            var bots = await GetCandidatesAsync(gameContext, camps).ConfigureAwait(false);
            var picked = BotTeamPicker.Pick(leader, members, [], bots.Where(bot => bot.RegularLeaderName == leader.Name), camps, wanted);
            if (!onlyRegulars)
            {
                picked.AddRange(BotTeamPicker.Pick(leader, members, picked, bots.Where(bot => bot.RegularLeaderName is null && bot.FormerRegularLeaderName != leader.Name), camps, wanted - picked.Count));
            }

            foreach (var candidate in picked)
            {
                if (await BringAsync(leader, candidate).ConfigureAwait(false) is { } bot)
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
    /// Sends one bot away for good, and gets another one instead.
    /// </summary>
    /// <param name="leader">The player who leads the team.</param>
    /// <param name="name">The name of the bot which should leave.</param>
    /// <param name="line">The class of the new one, see <see cref="BotBuild.GetLine"/>; <c>null</c>, if it doesn't matter.</param>
    /// <param name="onlyPureSupporter">If set to <c>true</c>, only an elf comes who spends nearly all of her points for energy.</param>
    /// <returns>The result. Nobody leaves unless there is somebody to come.</returns>
    public static async ValueTask<BotTeamResult> SwapAsync(Player leader, string name, byte? line, bool onlyPureSupporter = false)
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

        var members = leader.Party?.PartyList.OfType<Player>().ToList() ?? [];
        if (members.OfType<OfflinePlayer>().FirstOrDefault(bot => IsBot(bot) && string.Equals(bot.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } leaving)
        {
            return new BotTeamResult(BotTeamStatus.NotInTeam, []);
        }

        members.Remove(leaving);
        var camps = BotCamps.Get(leader.GameContext);
        var candidates = (await GetCandidatesAsync(leader.GameContext, camps).ConfigureAwait(false))
            .Where(bot => bot.RegularLeaderName is null
                          && bot.FormerRegularLeaderName != leader.Name
                          && bot.Name != leaving.Name
                          && (line is null || bot.BuildKey.Line == line)
                          && (!onlyPureSupporter || bot.IsPureSupporter));
        var picked = BotTeamPicker.Pick(leader, members, [], candidates, camps, MaximumSwapAttempts);
        if (picked.Count == 0)
        {
            return new BotTeamResult(BotTeamStatus.NobodyIsFree, []);
        }

        leaving.IsTeamMember = false;
        await leader.Party!.KickMySelfAsync(leaving).ConfigureAwait(false);
        if (leaving.RegularLeaderName == leader.Name)
        {
            await new DeleteFriendAction().DeleteFriendAsync(leader, leaving.Name).ConfigureAwait(false);
        }

        foreach (var candidate in picked)
        {
            if (await BringAsync(leader, candidate).ConfigureAwait(false) is { } bot)
            {
                leader.Logger.LogInformation("'{Player}' swapped {Leaving} for {Joined} ({Level}).", leader.Name, leaving.Name, bot.Name, bot.Level);
                return new BotTeamResult(BotTeamStatus.Success, [bot])
                {
                    Joined = [bot],
                    NewRegulars = await BotRegularTeam.AddAsync(leader, [bot]).ConfigureAwait(false),
                };
            }
        }

        return new BotTeamResult(BotTeamStatus.NobodyIsFree, []);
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

    /// <summary>
    /// Gets everybody who has time, also the ones which aren't in the game at the moment.
    /// </summary>
    private static async ValueTask<List<BotCandidate>> GetCandidatesAsync(IGameContext gameContext, BotCamps? camps)
    {
        var candidates = (await BotGuildFounder.GetBotsAsync(gameContext).ConfigureAwait(false))
            .Where(BotPartyHandler.IsAvailable)
            .Select(bot => BotCandidate.Create(bot, camps))
            .ToList();
        if (BotPopulation.Get(gameContext) is { } population)
        {
            candidates.AddRange(await population.GetAbsentCandidatesAsync().ConfigureAwait(false));
        }

        return candidates;
    }

    /// <summary>
    /// Brings the candidate into the party of the player, and into the game before, if it's not there.
    /// </summary>
    private static async ValueTask<OfflinePlayer?> BringAsync(Player leader, BotCandidate candidate)
    {
        var bot = candidate.Bot;
        if (candidate.Entry is { } entry && BotPopulation.Get(leader.GameContext) is { } population)
        {
            bot = await population.BringToAsync(entry, leader).ConfigureAwait(false);
        }

        return bot is not null && await JoinAsync(leader, bot).ConfigureAwait(false) ? bot : null;
    }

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
