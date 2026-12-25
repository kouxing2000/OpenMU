// <copyright file="BotGuildRequestView.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.Views.Guild;

/// <summary>
/// Takes the place of the dialogs in which a guild master answers the requests of others. A bot has no
/// client, so without it such a request would never get an answer - and block the guild of the requester.
/// </summary>
internal sealed class BotGuildRequestView : IShowGuildWarRequestPlugIn, IShowGuildRelationshipRequestPlugIn, IShowGuildJoinRequestPlugIn
{
    private readonly OfflinePlayer _bot;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotGuildRequestView"/> class.
    /// </summary>
    /// <param name="bot">The bot.</param>
    public BotGuildRequestView(OfflinePlayer bot)
    {
        this._bot = bot;
    }

    /// <inheritdoc />
    public ValueTask ShowRequestAsync(string requestingGuildName, GuildWarType warType)
    {
        BotGuildAnswerHandler.Schedule(this._bot, () => BotGuildAnswerHandler.AnswerWarAsync(this._bot));
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ShowRequestAsync(Player requestingGuildMaster, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        BotGuildAnswerHandler.Schedule(this._bot, () => BotGuildAnswerHandler.AnswerRelationshipAsync(this._bot, requestingGuildMaster, relationshipType, requestType));
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ShowGuildJoinRequestAsync(Player requester)
    {
        BotGuildAnswerHandler.Schedule(this._bot, () => BotGuildAnswerHandler.AnswerJoinRequestAsync(this._bot, requester));
        return ValueTask.CompletedTask;
    }
}
