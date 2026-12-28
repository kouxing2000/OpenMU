// <copyright file="TeammateOption.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// An option of a <see cref="TeammateDecision"/>.
/// </summary>
/// <param name="Id">The identifier, with which the answer refers to it.</param>
/// <param name="Text">What it means, in the language of the player.</param>
public sealed record TeammateOption(string Id, string Text);
