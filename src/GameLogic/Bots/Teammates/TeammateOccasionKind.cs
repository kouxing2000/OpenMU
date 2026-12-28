// <copyright file="TeammateOccasionKind.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// The kinds of <see cref="TeammateOccasion"/>s. They're part of the contract with the brains.
/// </summary>
public static class TeammateOccasionKind
{
    /// <summary>The player said something to the teammate.</summary>
    public const string FriendSpoke = "friend_spoke";

    /// <summary>The player just made this bot the teammate.</summary>
    public const string Adopted = "adopted";

    /// <summary>The two are in one party again, e.g. because the player entered the game.</summary>
    public const string MetAgain = "met_again";

    /// <summary>Nobody said anything for a while.</summary>
    public const string Quiet = "quiet";

    /// <summary>The teammate reached the next level.</summary>
    public const string LevelUp = "level_up";

    /// <summary>The player reached the next level.</summary>
    public const string FriendLevelUp = "friend_level_up";

    /// <summary>The teammate was killed.</summary>
    public const string Died = "died";

    /// <summary>The player was killed.</summary>
    public const string FriendDied = "friend_died";

    /// <summary>A monster dropped an excellent or ancient item for one of the two.</summary>
    public const string RareDrop = "rare_drop";

    /// <summary>A boss or another remarkable monster appeared near them.</summary>
    public const string BossNearby = "boss_nearby";

    /// <summary>The entrance of an event is open.</summary>
    public const string EventOpen = "event_open";

    /// <summary>The two finished an event.</summary>
    public const string EventFinished = "event_finished";

    /// <summary>The teammate bought something to wear, or a skill.</summary>
    public const string NewGear = "new_gear";

    /// <summary>The teammate got new wings.</summary>
    public const string NewWings = "new_wings";

    /// <summary>The player put on wings, or an excellent or ancient item.</summary>
    public const string FriendNewGear = "friend_new_gear";
}
