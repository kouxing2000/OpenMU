// <copyright file="BotCamps.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Immutable;
using Nito.AsyncEx;

/// <summary>
/// Knows the camps of the bot guilds of one game server. It's the one place which answers to which
/// camp a guild or a player belongs, and which guild leads the alliance of a camp.
/// </summary>
/// <remarks>
/// The camp follows from the name of the guild (see <see cref="BotGuildConfiguration"/>), so it stays the
/// same after a restart. The <see cref="BotGuildPlugIn"/> refreshes the guilds regularly.
/// </remarks>
internal sealed class BotCamps
{
    private ImmutableDictionary<uint, BotCamp> _campsByGuildId = ImmutableDictionary<uint, BotCamp>.Empty;

    /// <summary>
    /// Gets the bot guilds, ordered by camp and by the order of their configured names.
    /// </summary>
    public IReadOnlyList<BotGuild> Guilds { get; private set; } = [];

    /// <summary>
    /// Gets the identifier of the guild which leads the alliance of the ally camp: the guild of a
    /// player. It's 0 as long as the guilds of the camp are in no alliance.
    /// </summary>
    public uint AllyLeaderGuildId { get; private set; }

    /// <summary>
    /// Gets the identifier of the bot guild which leads the alliance of the enemy camp, or 0 if there is none.
    /// </summary>
    public uint EnemyLeaderGuildId { get; private set; }

    /// <summary>
    /// Gets the lock which has to be held while bots join or leave guilds, so that the founding of the
    /// guilds and the recruiting by a player don't move the same bot.
    /// </summary>
    public AsyncLock MembershipLock { get; } = new();

    /// <summary>
    /// Gets the alliances which a plugin refused, as pairs of the player's guild and the bot guild.
    /// </summary>
    public HashSet<(uint PlayerGuildId, uint BotGuildId)> RefusedAlliances { get; } = [];

    /// <summary>
    /// Gets the camps of the game server.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The camps, or <c>null</c> if the <see cref="BotGuildPlugIn"/> is not active.</returns>
    public static BotCamps? Get(IGameContext gameContext)
        => gameContext.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>()?.GetCamps(gameContext);

    /// <summary>
    /// Gets the camp of the guild.
    /// </summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>The camp, or <c>null</c> if the guild belongs to none.</returns>
    public BotCamp? GetCamp(uint guildId)
        => this._campsByGuildId.TryGetValue(guildId, out var camp) ? camp : null;

    /// <summary>
    /// Gets the camp of the player or bot. The members of the player's guild which leads the ally camp
    /// belong to that camp, too.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The camp, or <c>null</c> if the player belongs to none.</returns>
    public BotCamp? GetCamp(Player player)
        => player.GuildStatus is { } guildStatus ? this.GetCamp(guildStatus.GuildId) : null;

    /// <summary>
    /// Gets the bot guilds of the camp.
    /// </summary>
    /// <param name="camp">The camp.</param>
    /// <returns>The guilds of the camp.</returns>
    public IReadOnlyList<BotGuild> GetGuilds(BotCamp camp)
        => this.Guilds.Where(guild => guild.Camp == camp).ToList();

    /// <summary>
    /// Finds the bot guild with the name.
    /// </summary>
    /// <param name="name">The name of the guild; upper and lower case doesn't matter.</param>
    /// <returns>The guild, or <c>null</c> if it's no bot guild of this game server.</returns>
    public BotGuild? FindGuild(string name)
        => this.Guilds.FirstOrDefault(guild => string.Equals(guild.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Updates the known guilds and the leaders of the camps.
    /// </summary>
    /// <param name="guilds">The bot guilds.</param>
    /// <param name="allyLeaderGuildId">The identifier of the guild which leads the ally camp, or 0.</param>
    /// <param name="enemyLeaderGuildId">The identifier of the guild which leads the enemy camp, or 0.</param>
    public void Update(IReadOnlyList<BotGuild> guilds, uint allyLeaderGuildId, uint enemyLeaderGuildId)
    {
        var camps = guilds.ToImmutableDictionary(guild => guild.Id, guild => guild.Camp);
        if (allyLeaderGuildId != 0)
        {
            camps = camps.SetItem(allyLeaderGuildId, BotCamp.Ally);
        }

        this.Guilds = guilds;
        this.AllyLeaderGuildId = allyLeaderGuildId;
        this.EnemyLeaderGuildId = enemyLeaderGuildId;
        this._campsByGuildId = camps;
    }
}
