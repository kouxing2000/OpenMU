// <copyright file="TeammateCharacter.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// What a teammate knows about a character. A property which is <c>null</c> is unknown, and not sent.
/// </summary>
public sealed record TeammateCharacter
{
    /// <summary>
    /// Gets the name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the name of the class.
    /// </summary>
    public string? Class { get; init; }

    /// <summary>
    /// Gets the level, including the master level.
    /// </summary>
    public int Level { get; init; }

    /// <summary>
    /// Gets the points which the character has per stat, by the name of the stat.
    /// </summary>
    public IReadOnlyDictionary<string, int>? Stats { get; init; }

    /// <summary>
    /// Gets the points which the character didn't spend yet.
    /// </summary>
    public int? UnspentPoints { get; init; }

    /// <summary>
    /// Gets the money.
    /// </summary>
    public int? Money { get; init; }

    /// <summary>
    /// Gets the health in percent.
    /// </summary>
    public int? HealthPercent { get; init; }

    /// <summary>
    /// Gets the worn items by the name of the slot. An item which is missing isn't listed.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Gear { get; init; }

    /// <summary>
    /// Gets the level at which the character can change into its next class. If it isn't higher than the
    /// <see cref="Level"/>, the player can do it right now with the command /evolve.
    /// </summary>
    public int? NextClassChangeLevel { get; init; }
}
