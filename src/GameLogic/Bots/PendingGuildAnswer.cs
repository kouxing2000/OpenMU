// <copyright file="PendingGuildAnswer.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The answer of a bot to the request of another guild or player, waiting for the human-like delay to
/// pass (see <see cref="BotGuildAnswerHandler"/>).
/// </summary>
/// <param name="AnswerAtUtc">When the bot answers.</param>
/// <param name="AnswerAsync">Decides and gives the answer.</param>
internal sealed record PendingGuildAnswer(DateTime AnswerAtUtc, Func<ValueTask> AnswerAsync);
