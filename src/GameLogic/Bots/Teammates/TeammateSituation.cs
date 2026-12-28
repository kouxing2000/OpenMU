// <copyright file="TeammateSituation.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// Everything a teammate knows at the moment in which it thinks. It's sent to the brain as JSON, so the names of the
/// properties are part of the contract with the brains: add new ones, but don't rename or remove them.
/// </summary>
public sealed record TeammateSituation
{
    /// <summary>
    /// The version of the contract. It only increases when a brain has to be changed.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// Gets the version of the contract.
    /// </summary>
    public int Version { get; init; } = CurrentVersion;

    /// <summary>
    /// Gets what just happened.
    /// </summary>
    public required TeammateOccasion Occasion { get; init; }

    /// <summary>
    /// Gets the character of the teammate.
    /// </summary>
    public required TeammateCharacter Me { get; init; }

    /// <summary>
    /// Gets the character of the player.
    /// </summary>
    public required TeammateCharacter Friend { get; init; }

    /// <summary>
    /// Gets the other members of the party, with the name, the class and the level only.
    /// </summary>
    public IReadOnlyList<TeammateCharacter> Team { get; init; } = [];

    /// <summary>
    /// Gets the name of the map on which the teammate is.
    /// </summary>
    public string? Map { get; init; }

    /// <summary>
    /// Gets the local time of the server.
    /// </summary>
    public DateTime Time { get; init; }

    /// <summary>
    /// Gets what the teammate remembers.
    /// </summary>
    public required TeammateRecollection Memory { get; init; }

    /// <summary>
    /// Gets what the teammate can decide about itself.
    /// </summary>
    public IReadOnlyList<TeammateDecision> Decisions { get; init; } = [];

    /// <summary>
    /// Gets the limits of the answer.
    /// </summary>
    public required TeammateLimits Limits { get; init; }
}
