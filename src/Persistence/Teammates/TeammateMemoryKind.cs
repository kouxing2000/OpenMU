// <copyright file="TeammateMemoryKind.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// The kind of a <see cref="TeammateMemoryEntry"/>. The values are stored in the database.
/// </summary>
public enum TeammateMemoryKind
{
    /// <summary>
    /// Something the player said to the teammate.
    /// </summary>
    FriendSaid = 0,

    /// <summary>
    /// Something the teammate said to the player.
    /// </summary>
    TeammateSaid = 1,

    /// <summary>
    /// Something they experienced together.
    /// </summary>
    Event = 2,

    /// <summary>
    /// Something the teammate decided to remember, e.g. what the player likes.
    /// </summary>
    Note = 3,
}
