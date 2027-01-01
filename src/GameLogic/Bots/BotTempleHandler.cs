// <copyright file="BotTempleHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.GameLogic.MiniGames;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions;
using MUnique.OpenMU.GameLogic.PlayerActions.Items;
using MUnique.OpenMU.GameLogic.PlayerActions.MiniGames;

/// <summary>
/// Brings opponents into the private Illusion Temple of a player, and decides what the bots of both teams do about the
/// relic. The original event needs two teams of players. Here, as many bots of the other camp come as the team of the
/// player has members, with a similar level.
/// </summary>
internal static class BotTempleHandler
{
    /// <summary>
    /// The distance at which a bot takes the relic, or puts it into the storage.
    /// </summary>
    internal const int RelicDistance = PickupItemAction.MaximumPickupDistance;

    /// <summary>
    /// How many bots of a team go after an opponent who carries the relic. The others stay with the team.
    /// </summary>
    private const int HuntersPerTeam = 2;

    /// <summary>
    /// How many more bots are brought into the game than needed, because some may be busy.
    /// </summary>
    private const int SpareRivals = 5;

    /// <summary>
    /// How long to wait at most until the team of the player is inside, so that the numbers are equal. It's much less
    /// than the time until the event starts.
    /// </summary>
    private static readonly TimeSpan TeamTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan TeamCheckInterval = TimeSpan.FromMilliseconds(500);

    private static readonly TalkNpcAction TalkAction = new();
    private static readonly CloseNpcDialogAction CloseAction = new();
    private static readonly PickupItemAction PickupAction = new();

    /// <summary>
    /// Starts to bring the opponents in. It doesn't wait for them, because the player shouldn't have to.
    /// </summary>
    /// <param name="host">The player who started the private run.</param>
    /// <param name="team">The bots which follow the player.</param>
    /// <param name="temple">The event.</param>
    internal static void InviteRivals(Player host, IReadOnlyList<OfflinePlayer> team, IllusionTempleContext temple)
    {
        // The bots come through their own locks, so they must not inherit the one of the player.
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await BringRivalsAsync(host, team, temple).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    host.Logger.LogError(ex, "The opponents of '{Player}' couldn't come to the Illusion Temple.", host.Name);
                }
            });
        }
    }

    /// <summary>
    /// Brings as many opponents in as the team of the player has members.
    /// </summary>
    /// <param name="host">The player who started the private run.</param>
    /// <param name="team">The bots which follow the player.</param>
    /// <param name="temple">The event.</param>
    internal static async ValueTask BringRivalsAsync(Player host, IReadOnlyList<OfflinePlayer> team, IllusionTempleContext temple)
    {
        var deadline = DateTime.UtcNow + TeamTimeout;
        while (team.Any(bot => !ReferenceEquals(bot.CurrentMiniGame, temple)) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TeamCheckInterval).ConfigureAwait(false);
        }

        var teamSize = 1 + team.Count(bot => ReferenceEquals(bot.CurrentMiniGame, temple));
        var rivals = await FindRivalsAsync(host, teamSize, temple.Definition).ConfigureAwait(false);
        foreach (var rival in rivals)
        {
            rival.PendingBotActions.Enqueue(() => EnterAsRivalAsync(rival, temple));
        }

        host.Logger.LogInformation(
            "The {Count} opponents of '{Player}' ({Level}) in the Illusion Temple: {Rivals}.",
            rivals.Count,
            host.Name,
            host.Level,
            string.Join(", ", rivals.Select(rival => $"{rival.Name} ({rival.Level})")));
        if (rivals.Count > 0)
        {
            await host.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TempleRivalsFormat), rivals.Count, string.Join(' ', rivals.Select(rival => rival.Name))).ConfigureAwait(false);
            await host.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TempleHowToWin)).ConfigureAwait(false);
        }
        else
        {
            await host.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TempleWithoutRivals)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets what the bot should go for: the own storage while it carries the relic, the relic when it's the one of its
    /// team which fetches it, or the opponent who carries it.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="temple">The event.</param>
    /// <returns>The goal, or <c>null</c> if the bot just fights.</returns>
    internal static ILocateable? GetGoal(OfflinePlayer bot, IllusionTempleContext temple)
    {
        if (temple.GetTeam(bot) is not { } team)
        {
            return null;
        }

        if (ReferenceEquals(temple.RelicCarrier, bot))
        {
            return temple.GetStorage(team);
        }

        if (temple.FreeRelic is { } relic)
        {
            // An elf who heals the others only goes if there is nobody else.
            var messenger = GetTeamBots(temple, team)
                .Where(temple.CanCarryRelic)
                .OrderBy(member => BotBuild.IsSupportElf(member))
                .ThenBy(member => member.GetDistanceTo(relic.Position))
                .FirstOrDefault();
            return ReferenceEquals(messenger, bot) ? relic : null;
        }

        if (temple.RelicCarrier is not { IsAlive: true } carrier || temple.AreAllies(bot, carrier))
        {
            return null;
        }

        var hunters = GetTeamBots(temple, team)
            .Where(member => !BotBuild.IsPureSupporter(member))
            .OrderBy(member => member.GetDistanceTo(carrier.Position))
            .Take(HuntersPerTeam);
        return hunters.Contains(bot) ? carrier : null;
    }

    /// <summary>
    /// Takes the relic from the statue or from the ground, or puts it into the storage of the own team, if the bot stands
    /// next to it. Has to run in the MuHelper tick of the bot, because it changes the inventory.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="temple">The event.</param>
    internal static async ValueTask HandleRelicAsync(OfflinePlayer bot, IllusionTempleContext temple)
    {
        if (!bot.IsAlive
            || !ReferenceEquals(bot.CurrentMiniGame, temple)
            || GetGoal(bot, temple) is not { } goal
            || !bot.IsInRange(goal.Position, RelicDistance))
        {
            return;
        }

        if (goal is DroppedItem relic)
        {
            await PickupAction.PickupItemAsync(bot, relic.Id).ConfigureAwait(false);
        }
        else if (goal is NonPlayerCharacter npc)
        {
            await TalkAction.TalkToNpcAsync(bot, npc).ConfigureAwait(false);
            if (bot.OpenedNpc is not null)
            {
                await CloseAction.CloseNpcDialogAsync(bot).ConfigureAwait(false);
            }
        }
        else
        {
            // It's an opponent. The combat handler takes care of it.
        }
    }

    private static IEnumerable<OfflinePlayer> GetTeamBots(IllusionTempleContext temple, IllusionTempleTeam team)
        => temple.Map.GetPlayers().OfType<OfflinePlayer>().Where(bot => bot.IsAlive && temple.GetTeam(bot) == team);

    private static async ValueTask<IReadOnlyList<OfflinePlayer>> FindRivalsAsync(Player host, int count, MiniGameDefinition definition)
    {
        var gameContext = host.GameContext;
        if (BotFeaturePlugIn.GetConfiguration(gameContext)?.IsMapForbidden(definition.Entrance?.Map) == true)
        {
            return [];
        }

        var camps = BotCamps.Get(gameContext);
        var ownCamp = camps?.GetCamp(host) ?? BotCamp.Ally;
        var guilds = camps?.GetGuilds(ownCamp == BotCamp.Ally ? BotCamp.Enemy : BotCamp.Ally) ?? [];
        if (BotPopulation.Get(gameContext) is { } population)
        {
            if (guilds.Count > 0)
            {
                await population.BringGuildMembersAsync(guilds.Select(guild => guild.Id).ToList(), count + SpareRivals, entry => Math.Abs(entry.Level - host.Level)).ConfigureAwait(false);
            }
            else
            {
                await population.BringSimilarBotsAsync(host.Level, count + SpareRivals).ConfigureAwait(false);
            }
        }

        return (await BotGuildFounder.GetBotsAsync(gameContext).ConfigureAwait(false))
            .Where(BotPartyHandler.IsAvailable)
            .Where(bot => camps?.GetCamp(bot) != ownCamp)
            .Where(bot => definition.ArePlayerKillersAllowedToEnter || bot.SelectedCharacter?.State < HeroState.PlayerKiller1stStage)
            .OrderBy(bot => guilds.Count > 0 && camps?.GetCamp(bot) is null) // The other camp comes first.
            .ThenBy(bot => Math.Abs(bot.Level - host.Level))
            .Take(count)
            .ToList();
    }

    private static async ValueTask EnterAsRivalAsync(OfflinePlayer bot, IllusionTempleContext temple)
    {
        if (!BotPartyHandler.IsAvailable(bot))
        {
            return;
        }

        await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
        temple.AddRival(bot);
        if (temple.GetSpawnGate(bot) is not { } gate
            || await BotMiniGameHandler.EnterAsync(bot, temple, gate).ConfigureAwait(false) != EnterResult.Success)
        {
            temple.RemoveRival(bot);
        }
    }
}
