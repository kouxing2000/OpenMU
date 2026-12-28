// <copyright file="BotRosterEntry.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// What is known about a bot, also while it's not in the game (see <see cref="BotPopulation"/>).
/// </summary>
internal sealed class BotRosterEntry
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BotRosterEntry"/> class.
    /// </summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="slot">The slot of the character.</param>
    /// <param name="name">The name of the character.</param>
    public BotRosterEntry(string loginName, byte slot, string name)
    {
        this.LoginName = loginName;
        this.Slot = slot;
        this.Name = name;
    }

    /// <summary>
    /// Gets the login name of the account.
    /// </summary>
    public string LoginName { get; }

    /// <summary>
    /// Gets the slot of the character.
    /// </summary>
    public byte Slot { get; }

    /// <summary>
    /// Gets the name of the character.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets a value indicating whether the bot is a companion.
    /// </summary>
    public bool IsCompanion => BotCompanions.IsCompanion(this.LoginName);

    /// <summary>
    /// Gets or sets the class of the character.
    /// </summary>
    public CharacterClass? CharacterClass { get; set; }

    /// <summary>
    /// Gets or sets the level.
    /// </summary>
    public int Level { get; set; } = 1;

    /// <summary>
    /// Gets or sets the number of the map on which the bot is, or on which it left the game.
    /// </summary>
    public short? MapNumber { get; set; }

    /// <summary>
    /// Gets or sets the position on the map.
    /// </summary>
    public Point Position { get; set; }

    /// <summary>
    /// Gets or sets the position in its guild.
    /// </summary>
    public GuildPosition GuildPosition { get; set; }

    /// <summary>
    /// Gets or sets the name of the character to whose regular team the bot belongs, see <see cref="BotRegularTeam"/>.
    /// </summary>
    public string? RegularLeaderName { get; set; }

    /// <summary>
    /// Gets or sets the name of the character which sent the bot away from its regular team.
    /// </summary>
    public string? FormerRegularLeaderName { get; set; }

    /// <summary>
    /// Gets or sets the time at which the bot was needed for the last time.
    /// </summary>
    public DateTime NeededUtc { get; set; }

    /// <summary>
    /// Gets or sets the place of a player at which the bot is or was the last time.
    /// </summary>
    public BotPlace? Place { get; set; }

    /// <summary>
    /// Gets or sets the number of the map which the bot left although a player was there.
    /// </summary>
    public short? LeftMapNumber { get; set; }

    /// <summary>
    /// Gets or sets the time until which the bot doesn't return to the map which it left.
    /// </summary>
    public DateTime StaysAwayUntilUtc { get; set; }

    /// <summary>
    /// Creates the entry of a character.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="character">The character.</param>
    /// <returns>The entry.</returns>
    public static BotRosterEntry Create(Account account, Character character)
        => new(account.LoginName, character.CharacterSlot, character.Name)
        {
            CharacterClass = character.CharacterClass,
            Level = (int)(character.Attributes.FirstOrDefault(attribute => attribute.Definition == Stats.Level)?.Value ?? 1),
            MapNumber = (character.CurrentMap ?? character.CharacterClass?.HomeMap)?.Number,
            Position = new Point(character.PositionX, character.PositionY),
        };

    /// <summary>
    /// Takes over what changed since the bot entered the game.
    /// </summary>
    /// <param name="bot">The bot.</param>
    public void Update(BotPlayer bot)
    {
        if (bot.SelectedCharacter is not { } character || bot.Attributes is null)
        {
            return;
        }

        this.CharacterClass = character.CharacterClass;
        this.Level = bot.Level;
        this.RegularLeaderName = bot.RegularLeaderName;
        this.FormerRegularLeaderName = bot.FormerRegularLeaderName;
        if (bot.CurrentMap is { } map)
        {
            this.MapNumber = map.Definition.Number;
            this.Position = bot.Position;
        }

        if (bot.GuildStatus is { } guildStatus)
        {
            this.GuildPosition = guildStatus.Position;
        }
    }
}
