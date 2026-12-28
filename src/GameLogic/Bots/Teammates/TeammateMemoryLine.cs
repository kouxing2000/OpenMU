// <copyright file="TeammateMemoryLine.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// A line of the memory.
/// </summary>
/// <param name="At">The time (UTC).</param>
/// <param name="Who">"friend" for the player, "me" for the teammate, or "event" for something which happened.</param>
/// <param name="Text">The text.</param>
/// <param name="MyCharacter">The name of the character which the teammate had at that time, if it was another one than now.</param>
/// <param name="FriendCharacter">The name of the character which the player had at that time, if it was another one than now.</param>
public sealed record TeammateMemoryLine(DateTime At, string Who, string Text, string? MyCharacter = null, string? FriendCharacter = null);
