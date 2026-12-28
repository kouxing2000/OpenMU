// <copyright file="TeammateFriend.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

/// <summary>A friend of a player who talks with the help of a language model: an old friend, or just a bot.</summary>
/// <param name="ProfileId">The identifier of the profile with which the player met this friend the last time. It stands for the friend.</param>
/// <param name="Name">The name of the old friend, or of the bot.</param>
/// <param name="IsOldFriend">Whether it's somebody whom the player knew before, so that it can be another bot each time.</param>
/// <param name="LoginName">The login name of the player; <c>null</c>, if none of the characters exists anymore.</param>
/// <param name="Background">What the player wrote about this friend.</param>
/// <param name="FriendsSince">The time (UTC) at which they became friends.</param>
/// <param name="LastTalkAt">The time (UTC) at which one of the two said something the last time; <c>null</c>, if they never talked.</param>
/// <param name="MemoryCount">The number of things the friend remembers.</param>
/// <param name="Characters">The characters with which the two met each other, the latest first.</param>
public sealed record TeammateFriend(
    Guid ProfileId,
    string Name,
    bool IsOldFriend,
    string? LoginName,
    string Background,
    DateTime FriendsSince,
    DateTime? LastTalkAt,
    int MemoryCount,
    IReadOnlyList<TeammateCharacters> Characters)
{
    /// <summary>Gets a value indicating whether the friend currently is a teammate of the player.</summary>
    public bool IsActive => this.Characters.Any(characters => characters.IsActive);
}
