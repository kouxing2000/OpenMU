// <copyright file="TeammateCharacters.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

/// <summary>The characters which a friend and the player played together.</summary>
/// <param name="ProfileId">The identifier of the profile.</param>
/// <param name="TeammateName">The name of the bot.</param>
/// <param name="FriendName">The name of the character of the player.</param>
/// <param name="IsActive">Whether the bot currently is this friend.</param>
/// <param name="LastAdoptedAt">The time (UTC) at which the player chose it the last time.</param>
public sealed record TeammateCharacters(Guid ProfileId, string TeammateName, string FriendName, bool IsActive, DateTime LastAdoptedAt);
