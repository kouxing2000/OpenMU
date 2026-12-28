// <copyright file="OldFriend.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// An old friend of the player, who a teammate can be.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Background">What the player wrote about the friend: who it is, and what they went through together.</param>
internal sealed record OldFriend(string Name, string Background);
