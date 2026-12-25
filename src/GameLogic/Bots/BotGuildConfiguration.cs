// <copyright file="BotGuildConfiguration.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// Configuration of the <see cref="BotGuildPlugIn"/>: the guilds of the two camps, how their masters
/// answer the requests of the players, and the size and the end of the guild wars.
/// </summary>
/// <remarks>
/// The limits apply per game server. The names decide to which camp a guild belongs, so they should be
/// chosen before the feature is activated for the first time: a guild whose name was removed here isn't
/// recognized anymore.
/// </remarks>
public class BotGuildConfiguration
{
    /// <summary>
    /// The highest number of characters of a guild name.
    /// </summary>
    internal const int MaximumGuildNameLength = 8;

    /// <summary>
    /// The default of <see cref="AllyGuildNames"/>.
    /// </summary>
    internal const string DefaultAllyGuildNames = "Aurora, Phoenix, Sentinel, Vanguard, Griffin, Paladins, Liberty, Radiance";

    /// <summary>
    /// The default of <see cref="EnemyGuildNames"/>.
    /// </summary>
    internal const string DefaultEnemyGuildNames = "Nemesis, Reapers, Shadow, Warlords, Vipers, Inferno, Havoc, Ravagers";

    /// <summary>
    /// The default of <see cref="PlayerGuildName"/>.
    /// </summary>
    internal const string DefaultPlayerGuildName = "Justice";

    /// <summary>
    /// Gets or sets the number of bot guilds in each of the two camps.
    /// </summary>
    /// <remarks>
    /// An alliance has at most five guilds in the original game, and the guild of the player is one of them.
    /// </remarks>
    [Range(1, 4)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_GuildsPerCamp_Name), Description = nameof(PlugInResources.BotGuildConfiguration_GuildsPerCamp_Description))]
    public int GuildsPerCamp { get; set; } = 4;

    /// <summary>
    /// Gets or sets the names of the guilds which fight on the side of the players, separated by commas.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_AllyGuildNames_Name), Description = nameof(PlugInResources.BotGuildConfiguration_AllyGuildNames_Description))]
    public string AllyGuildNames { get; set; } = DefaultAllyGuildNames;

    /// <summary>
    /// Gets or sets the names of the guilds which fight against the players, separated by commas.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_EnemyGuildNames_Name), Description = nameof(PlugInResources.BotGuildConfiguration_EnemyGuildNames_Description))]
    public string EnemyGuildNames { get; set; } = DefaultEnemyGuildNames;

    /// <summary>
    /// Gets or sets the name of the one guild whose master every player can become with the chat command
    /// '/leader'. It leads the ally camp. If it's empty, the command isn't available.
    /// </summary>
    /// <remarks>
    /// The guild belongs to nobody in particular: whoever uses the command last is its master. That's meant
    /// for a server on which somebody plays alone or with friends, with several characters or accounts.
    /// </remarks>
    [StringLength(MaximumGuildNameLength)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_PlayerGuildName_Name), Description = nameof(PlugInResources.BotGuildConfiguration_PlayerGuildName_Description))]
    public string PlayerGuildName { get; set; } = DefaultPlayerGuildName;

    /// <summary>
    /// Gets or sets a value indicating whether the guilds of the ally camp join the alliance of a
    /// player's guild on their own, as soon as its guild master is in the game.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_JoinPlayerAlliance_Name), Description = nameof(PlugInResources.BotGuildConfiguration_JoinPlayerAlliance_Description))]
    public bool JoinPlayerAlliance { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the alliances of the two camps are hostile to each other,
    /// so that their members can be attacked without becoming a player killer.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_AreCampsHostile_Name), Description = nameof(PlugInResources.BotGuildConfiguration_AreCampsHostile_Description))]
    public bool AreCampsHostile { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the masters of the bot guilds accept guild wars.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_AcceptWars_Name), Description = nameof(PlugInResources.BotGuildConfiguration_AcceptWars_Description))]
    public bool AcceptWars { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the masters of the guilds of the ally camp accept alliances.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_AcceptAlliances_Name), Description = nameof(PlugInResources.BotGuildConfiguration_AcceptAlliances_Description))]
    public bool AcceptAlliances { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the masters of the bot guilds accept players as members.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_AcceptJoinRequests_Name), Description = nameof(PlugInResources.BotGuildConfiguration_AcceptJoinRequests_Description))]
    public bool AcceptJoinRequests { get; set; } = true;

    /// <summary>
    /// Gets or sets the least number of fighters which the bots bring to a guild war, even when the
    /// player comes alone.
    /// </summary>
    [Range(1, 50)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_MinimumWarFighters_Name), Description = nameof(PlugInResources.BotGuildConfiguration_MinimumWarFighters_Description))]
    public int MinimumWarFighters { get; set; } = 2;

    /// <summary>
    /// Gets or sets the highest number of fighters on each side of a guild war.
    /// </summary>
    [Range(1, 100)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_MaximumWarFighters_Name), Description = nameof(PlugInResources.BotGuildConfiguration_MaximumWarFighters_Description))]
    public int MaximumWarFighters { get; set; } = 50;

    /// <summary>
    /// Gets or sets the time in minutes after which a guild war ends, and the guild with the higher score wins.
    /// </summary>
    [Range(1, 240)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_MaximumWarMinutes_Name), Description = nameof(PlugInResources.BotGuildConfiguration_MaximumWarMinutes_Description))]
    public int MaximumWarMinutes { get; set; } = 30;

    /// <summary>
    /// Gets or sets the score which wins a guild war with few fighters.
    /// </summary>
    [Range(1, 200)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_MinimumWarScore_Name), Description = nameof(PlugInResources.BotGuildConfiguration_MinimumWarScore_Description))]
    public int MinimumWarScore { get; set; } = 20;

    /// <summary>
    /// Gets or sets the score which each fighter of a side adds to the score which wins the guild war.
    /// </summary>
    [Range(0, 50)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_WarScorePerFighter_Name), Description = nameof(PlugInResources.BotGuildConfiguration_WarScorePerFighter_Description))]
    public int WarScorePerFighter { get; set; } = 4;

    /// <summary>
    /// Gets or sets the highest score which is ever needed to win a guild war.
    /// </summary>
    [Range(1, 200)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.BotGuildConfiguration_MaximumWarScore_Name), Description = nameof(PlugInResources.BotGuildConfiguration_MaximumWarScore_Description))]
    public int MaximumWarScore { get; set; } = 200;

    /// <summary>
    /// Gets the usable guild names of the camp. Names which are too long or used twice are left out, and so is
    /// the one of the players' guild.
    /// </summary>
    /// <param name="camp">The camp.</param>
    /// <returns>The names, in the configured order.</returns>
    internal IReadOnlyList<string> GetGuildNames(BotCamp camp)
    {
        string[] playerNames = this.GetPlayerGuildName() is { } playerGuildName ? [playerGuildName] : [];
        var allyNames = ParseNames(this.AllyGuildNames).Except(playerNames, StringComparer.OrdinalIgnoreCase).ToList();
        return camp == BotCamp.Ally
            ? allyNames
            : ParseNames(this.EnemyGuildNames).Except(allyNames.Concat(playerNames), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Gets the usable name of the guild whose master every player can become.
    /// </summary>
    /// <returns>The name, or <c>null</c> if there is none, or if it's too long.</returns>
    internal string? GetPlayerGuildName()
        => this.PlayerGuildName?.Trim() is { Length: > 0 and <= MaximumGuildNameLength } name ? name : null;

    /// <summary>
    /// Gets the score which wins a guild war.
    /// </summary>
    /// <param name="fightersPerSide">The number of fighters on the bigger side.</param>
    /// <returns>The score. The client and the server handle it as a single byte.</returns>
    internal byte GetWarScore(int fightersPerSide)
    {
        var maximum = Math.Clamp(this.MaximumWarScore, 1, byte.MaxValue);
        var minimum = Math.Clamp(this.MinimumWarScore, 1, maximum);
        return (byte)Math.Clamp(fightersPerSide * this.WarScorePerFighter, minimum, maximum);
    }

    private static List<string> ParseNames(string? names)
        => (names ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => name.Length <= MaximumGuildNameLength)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
