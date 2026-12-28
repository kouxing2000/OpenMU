// <copyright file="TeammateDecision.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// Something which the teammate decides about itself. The player can talk it into another option.
/// </summary>
/// <param name="Name">The name, with which the answer refers to it.</param>
/// <param name="Title">What it is about, in the language of the player.</param>
/// <param name="Current">The identifier of the current option; <c>null</c>, if it has no preference.</param>
/// <param name="Options">The options.</param>
/// <param name="Note">What the teammate should consider, if there is something.</param>
public sealed record TeammateDecision(string Name, string Title, string? Current, IReadOnlyList<TeammateOption> Options, string? Note = null);
