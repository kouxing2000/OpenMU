// <copyright file="TeammateProfile.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// The friendship between a character of a player and a bot which talks with the help of a language model.
/// </summary>
/// <remarks>
/// An old friend can be another bot each time. The profiles of an account with the same <see cref="OldFriendName"/> are
/// the characters of one person, who remembers all of it.
/// </remarks>
public class TeammateProfile
{
    /// <summary>
    /// Gets or sets the identifier.
    /// </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Gets or sets the character identifier of the bot.
    /// </summary>
    public Guid TeammateId { get; set; }

    /// <summary>
    /// Gets or sets the last known character name of the bot.
    /// </summary>
    public string TeammateName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the character identifier of the player.
    /// </summary>
    public Guid FriendId { get; set; }

    /// <summary>
    /// Gets or sets the last known character name of the player.
    /// </summary>
    public string FriendName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the account identifier of the player.
    /// </summary>
    public Guid FriendAccountId { get; set; }

    /// <summary>
    /// Gets or sets the time (UTC) at which they became friends.
    /// </summary>
    public DateTime AdoptedAt { get; set; }

    /// <summary>
    /// Gets or sets the time (UTC) at which the player chose this teammate the last time.
    /// </summary>
    public DateTime LastAdoptedAt { get; set; } = DateTime.UnixEpoch;

    /// <summary>
    /// Gets or sets a value indicating whether the bot currently talks with the help of a language model.
    /// If not, it's an ordinary bot again, but its memory is kept.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Gets or sets the name of the old friend of the player which the bot is; empty, if it's just a bot.
    /// </summary>
    public string OldFriendName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets what the player wrote about this old friend: who it is, and what they went through together.
    /// </summary>
    public string Background { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the decisions which the bot made because of their talks, as JSON object of names and values.
    /// </summary>
    public string Choices { get; set; } = "{}";

    /// <summary>
    /// Gets the key of the person behind the profile. An old friend is the same person, no matter which bot it is this time,
    /// and with which character of the account the player meets it. A bot which is nobody else is a person of its own.
    /// </summary>
    /// <returns>The key, which all profiles of the person have in common.</returns>
    public string GetPersonKey()
        => this.OldFriendName.Length == 0 || this.FriendAccountId == Guid.Empty
            ? this.Id.ToString()
            : $"{this.FriendAccountId} {this.OldFriendName.ToUpperInvariant()}";
}
