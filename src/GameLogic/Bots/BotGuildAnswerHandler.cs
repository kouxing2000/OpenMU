// <copyright file="BotGuildAnswerHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameLogic.Views.Guild;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Answers the requests to the masters of the bot guilds - for a guild war, an alliance or a place in
/// the guild - after a human-like delay, through the same actions which handle the answer of a player.
/// </summary>
internal static class BotGuildAnswerHandler
{
    /// <summary>
    /// The least time a bot thinks about a request, so that the answer doesn't look automated.
    /// </summary>
    private static readonly TimeSpan MinimumAnswerDelay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The longest time a bot thinks about a request.
    /// </summary>
    private static readonly TimeSpan MaximumAnswerDelay = TimeSpan.FromSeconds(5);

    private static readonly GuildWarAnswerAction WarAnswerAction = new();

    private static readonly GuildRelationshipChangeAction RelationshipAction = new();

    private static readonly GuildRequestAnswerAction JoinAnswerAction = new();

    /// <summary>
    /// Schedules an answer. It's given in the tick of the bot, see <see cref="ProcessAsync"/>.
    /// </summary>
    /// <param name="bot">The bot which was asked.</param>
    /// <param name="answerAsync">Decides and gives the answer.</param>
    internal static void Schedule(OfflinePlayer bot, Func<ValueTask> answerAsync)
    {
        var delay = MinimumAnswerDelay
                    + TimeSpan.FromMilliseconds(Rand.NextInt(0, (int)(MaximumAnswerDelay - MinimumAnswerDelay).TotalMilliseconds + 1));
        bot.PendingGuildAnswers.Enqueue(new PendingGuildAnswer(DateTime.UtcNow + delay, answerAsync));
    }

    /// <summary>
    /// Gives the answers whose delay passed; called from the bot's regular evaluation tick.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="utcNow">Overrides the current time (used by tests).</param>
    internal static async ValueTask ProcessAsync(OfflinePlayer bot, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        while (bot.PendingGuildAnswers.TryPeek(out var answer)
               && now >= answer.AnswerAtUtc
               && bot.PendingGuildAnswers.TryDequeue(out answer))
        {
            await answer.AnswerAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Answers the request for a guild war.
    /// </summary>
    /// <param name="bot">The master of the bot guild.</param>
    internal static async ValueTask AnswerWarAsync(OfflinePlayer bot)
    {
        if (bot.GuildWarContext is not { State: GuildWarState.Requested, Requester: { } requester } context)
        {
            return;
        }

        if (bot.GameContext is not IGameServerContext gameContext
            || BotGuildPlugIn.GetConfiguration(gameContext) is not { AcceptWars: true }
            || !IsInGame(requester)
            || requester.GuildStatus is not { } requesterGuild
            || bot.GuildStatus is not { } ownGuild
            || !ReferenceEquals(requester.GuildWarContext?.Score, context.Score)
            || context.WarType != GuildWarType.Normal
            || bot.CurrentMiniGame is not null
            || BotPartyHandler.HasHumanCompanion(bot)
            || await gameContext.GuildServer.GetGuildRelationshipAsync(requesterGuild.GuildId, ownGuild.GuildId).ConfigureAwait(false) == GuildRelationship.Union)
        {
            bot.Logger.LogDebug("Bot '{Name}' declines the guild war with '{Requester}'.", bot.Name, requester.Name);
            await WarAnswerAction.ProcessAnswerAsync(bot, false).ConfigureAwait(false);

            // The game itself tells the requester nothing about it.
            await requester.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildDeclinedWarFormat), context.Score.FirstGuildName).ConfigureAwait(false);
            return;
        }

        // The game takes the party of the master into the war, so the party of other bots has to go first.
        await BotPartyHandler.LeaveBotPartyAsync(bot).ConfigureAwait(false);
        await BotGuildPlugIn.StartWarAsync(gameContext, bot, requester, () => WarAnswerAction.ProcessAnswerAsync(bot, true)).ConfigureAwait(false);
    }

    /// <summary>
    /// Answers the request for a change of the relationship between two guilds.
    /// </summary>
    /// <param name="bot">The master of the bot guild.</param>
    /// <param name="requester">The master of the other guild.</param>
    /// <param name="relationshipType">The type of the relationship.</param>
    /// <param name="requestType">The type of the request.</param>
    internal static async ValueTask AnswerRelationshipAsync(OfflinePlayer bot, Player requester, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        var isAccepted = IsInGame(requester)
                         && (relationshipType, requestType) switch
                         {
                             (GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join) => await IsAllianceAcceptedAsync(bot, requester).ConfigureAwait(false),
                             (GuildRelationshipType.Hostility, GuildRelationshipRequestType.Leave) => true,
                             _ => false,
                         };
        await RelationshipAction.ProcessResponseAsync(bot, relationshipType, requestType, isAccepted).ConfigureAwait(false);
        if (isAccepted && relationshipType == GuildRelationshipType.Alliance)
        {
            BotGuildPlugIn.RequestDiplomacyCheck(bot.GameContext);
        }
    }

    /// <summary>
    /// Answers the request of a player for a place in the guild.
    /// </summary>
    /// <param name="bot">The master of the bot guild.</param>
    /// <param name="requester">The player.</param>
    internal static async ValueTask AnswerJoinRequestAsync(OfflinePlayer bot, Player requester)
    {
        if (!ReferenceEquals(bot.LastGuildRequester, requester))
        {
            return;
        }

        try
        {
            var isAccepted = BotGuildPlugIn.GetConfiguration(bot.GameContext) is { AcceptJoinRequests: true };
            await JoinAnswerAction.AnswerRequestAsync(bot, isAccepted).ConfigureAwait(false);
        }
        finally
        {
            // The action keeps a requester who left the game, and nobody else could ask anymore.
            bot.LastGuildRequester = null;
        }
    }

    private static bool IsInGame(Player player)
        => player.SelectedCharacter is not null && !player.PlayerState.CurrentState.IsDisconnectedOrFinished();

    private static async ValueTask<bool> IsAllianceAcceptedAsync(OfflinePlayer bot, Player requester)
    {
        // The size is checked again, because other guilds may have joined during the delay.
        return bot.GameContext is IGameServerContext gameContext
               && BotGuildPlugIn.GetConfiguration(gameContext) is { AcceptAlliances: true }
               && BotCamps.Get(gameContext) is { } camps
               && camps.GetCamp(bot) == BotCamp.Ally
               && requester.GuildStatus is { } requesterGuild
               && (camps.AllyLeaderGuildId == 0 || camps.AllyLeaderGuildId == requesterGuild.GuildId)
               && await new BotCampDiplomacy(gameContext, camps, bot.Logger).HasFreePlaceAsync(requesterGuild.GuildId, requester).ConfigureAwait(false);
    }
}
