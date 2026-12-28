// <copyright file="TeammateRecollection.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// The part of the memory which a teammate has in mind at the moment.
/// </summary>
public sealed record TeammateRecollection
{
    /// <summary>
    /// Gets the time (UTC) since when the two are friends.
    /// </summary>
    public DateTime FriendsSince { get; init; }

    /// <summary>
    /// Gets the time (UTC) of the latest thing it remembers, before the current one.
    /// </summary>
    public DateTime? LastContact { get; init; }

    /// <summary>
    /// Gets what the player wrote about the old friend who the teammate is.
    /// </summary>
    public string? Background { get; init; }

    /// <summary>
    /// Gets what the teammate decided to remember, the oldest first.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Gets older lines and experiences which have to do with the occasion, the oldest first.
    /// </summary>
    public IReadOnlyList<TeammateMemoryLine> Related { get; init; } = [];

    /// <summary>
    /// Gets the latest lines and experiences, the oldest first. What the player just said is the last one.
    /// </summary>
    public IReadOnlyList<TeammateMemoryLine> Recent { get; init; } = [];
}
