// <copyright file="TeammateOccasion.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// The reason why a teammate thinks.
/// </summary>
/// <param name="Kind">What happened, one of the <see cref="TeammateOccasionKind"/>. More may be added, and the <paramref name="Text"/> explains all of them.</param>
/// <param name="Text">What the player said, or what happened, in the language of the player.</param>
/// <param name="Channel">Where the player said it: "party", "whisper" or "nearby"; otherwise <c>null</c>.</param>
/// <param name="IsAnswerExpected">If <c>true</c>, the player waits for an answer. Otherwise, silence is fine, too.</param>
public sealed record TeammateOccasion(string Kind, string Text, string? Channel = null, bool IsAnswerExpected = false);
