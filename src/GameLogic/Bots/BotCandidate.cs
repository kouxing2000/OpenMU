// <copyright file="BotCandidate.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Somebody who can be chosen for the team of a player, no matter whether it's in the game at the moment.
/// </summary>
/// <param name="Name">The name of the character.</param>
/// <param name="CharacterClass">The class of the character.</param>
/// <param name="Level">The level.</param>
/// <param name="Camp">The camp of its guild, or <c>null</c> if it belongs to none.</param>
/// <param name="RegularLeaderName">The name of the character to whose regular team it belongs.</param>
/// <param name="FormerRegularLeaderName">The name of the character which sent it away from its regular team.</param>
internal sealed record BotCandidate(string Name, CharacterClass? CharacterClass, int Level, BotCamp? Camp, string? RegularLeaderName, string? FormerRegularLeaderName)
{
    /// <summary>
    /// Gets the bot, or <c>null</c> if it's not in the game.
    /// </summary>
    public OfflinePlayer? Bot { get; private init; }

    /// <summary>
    /// Gets what is known about the bot which is not in the game.
    /// </summary>
    public BotRosterEntry? Entry { get; private init; }

    /// <summary>
    /// Gets a value indicating whether it's an elf who heals.
    /// </summary>
    public bool IsHealer => BotBuild.IsSupportElf(this.CharacterClass, this.Name);

    /// <summary>
    /// Gets a value indicating whether it's an elf who spends nearly all of her points for energy, see <see cref="BotBuild.IsPureSupporter(CharacterClass?, string?)"/>.
    /// </summary>
    public bool IsPureSupporter => BotBuild.IsPureSupporter(this.CharacterClass, this.Name);

    /// <summary>
    /// Gets the line of the class and the build.
    /// </summary>
    public (byte Line, int Slot) BuildKey => BotBuild.GetBuildKey(this.CharacterClass, this.Name);

    /// <summary>
    /// Creates the candidate for a bot in the game.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="camps">The camps of the bot guilds.</param>
    /// <returns>The candidate.</returns>
    public static BotCandidate Create(OfflinePlayer bot, BotCamps? camps)
        => new(bot.Name, bot.SelectedCharacter?.CharacterClass, bot.Level, camps?.GetCamp(bot), bot.RegularLeaderName, bot.FormerRegularLeaderName) { Bot = bot };

    /// <summary>
    /// Creates the candidate for a bot which is not in the game.
    /// </summary>
    /// <param name="entry">What is known about the bot.</param>
    /// <param name="camp">The camp of its guild.</param>
    /// <returns>The candidate.</returns>
    public static BotCandidate Create(BotRosterEntry entry, BotCamp? camp)
        => new(entry.Name, entry.CharacterClass, entry.Level, camp, entry.RegularLeaderName, entry.FormerRegularLeaderName) { Entry = entry };
}
