// <copyright file="TeammateLimits.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// The limits of an answer.
/// </summary>
/// <param name="Language">The language of the player, e.g. "zh-CN".</param>
/// <param name="MaximumCharacters">The number of characters which the teammate can say at once. The rest is cut off.</param>
/// <param name="Gestures">The names of the gestures it can make.</param>
public sealed record TeammateLimits(string Language, int MaximumCharacters, IReadOnlyList<string> Gestures);
