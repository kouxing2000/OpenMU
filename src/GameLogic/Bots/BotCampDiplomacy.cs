// <copyright file="BotCampDiplomacy.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.ComponentModel;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.Views.Guild;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Forms the two alliances of the bot guilds: the ones of the enemy camp among themselves, the ones of
/// the ally camp with the guild of a player.
/// </summary>
internal sealed class BotCampDiplomacy
{
    private readonly IGameServerContext _gameContext;
    private readonly BotCamps _camps;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotCampDiplomacy"/> class.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="camps">The camps.</param>
    /// <param name="logger">The logger.</param>
    public BotCampDiplomacy(IGameServerContext gameContext, BotCamps camps, ILogger logger)
    {
        this._gameContext = gameContext;
        this._camps = camps;
        this._logger = logger;
    }

    private IGuildServer GuildServer => this._gameContext.GuildServer;

    /// <summary>
    /// Finds the guild which leads the alliance of the ally camp.
    /// </summary>
    /// <param name="guilds">The bot guilds.</param>
    /// <returns>The identifier of the player's guild, or 0 if the ally camp is in no alliance.</returns>
    public async ValueTask<uint> FindAllyLeaderAsync(IReadOnlyList<BotGuild> guilds)
    {
        foreach (var guild in guilds.Where(guild => guild.Camp == BotCamp.Ally))
        {
            if (await this.GetAllianceMasterAsync(guild.Id).ConfigureAwait(false) is var masterId and not 0
                && guilds.All(botGuild => botGuild.Id != masterId))
            {
                return masterId;
            }
        }

        return 0;
    }

    /// <summary>
    /// Makes sure that all guilds of the enemy camp are in one alliance.
    /// </summary>
    /// <param name="guilds">The bot guilds.</param>
    /// <returns>The identifier of the guild which leads the enemy camp, or 0 if the camp has no guild.</returns>
    public async ValueTask<uint> EnsureEnemyAllianceAsync(IReadOnlyList<BotGuild> guilds)
    {
        var enemies = guilds.Where(guild => guild.Camp == BotCamp.Enemy).ToList();
        if (enemies.Count == 0)
        {
            return 0;
        }

        var leader = enemies[0];
        foreach (var guild in enemies)
        {
            if (await this.GuildServer.IsAllianceMasterAsync(guild.Id).ConfigureAwait(false))
            {
                leader = guild;
                break;
            }
        }

        var maximumSize = GetMaximumAllianceSize(await this.FindGuildMasterAsync(leader.Id).ConfigureAwait(false));
        foreach (var guild in enemies.Where(guild => guild.Id != leader.Id))
        {
            if (await this.GetAllianceMasterAsync(guild.Id).ConfigureAwait(false) == 0
                && await this.HasFreePlaceAsync(leader.Id, maximumSize).ConfigureAwait(false))
            {
                var result = await this.GuildServer.CreateAllianceAsync(leader.Id, guild.Id).ConfigureAwait(false);
                this._logger.LogInformation("The guild '{Guild}' joins the enemy alliance of '{Leader}': {Result}.", guild.Name, leader.Name, result);
            }
        }

        return leader.Id;
    }

    /// <summary>
    /// Creates or removes the hostility between the camps.
    /// </summary>
    /// <remarks>
    /// It's a relationship of two bot guilds, never of the player's guild: every guild has just one direct
    /// hostility, and the one of the player's guild is up to the player. All allied guilds inherit it.
    /// </remarks>
    /// <param name="guilds">The bot guilds.</param>
    /// <param name="enemyLeaderGuildId">The identifier of the guild which leads the enemy camp, or 0.</param>
    /// <param name="areHostile">Whether the camps should be hostile to each other.</param>
    public async ValueTask EnsureHostilityAsync(IReadOnlyList<BotGuild> guilds, uint enemyLeaderGuildId, bool areHostile)
    {
        if (enemyLeaderGuildId == 0
            || guilds.FirstOrDefault(guild => guild.Camp == BotCamp.Ally) is not { } ally
            || await this.GuildServer.GetGuildAsync(ally.Id).ConfigureAwait(false) is not { } allyGuild
            || await this.GuildServer.GetGuildAsync(enemyLeaderGuildId).ConfigureAwait(false) is not { } enemyGuild)
        {
            return;
        }

        var hasDirectHostility = allyGuild.Hostility is { } hostility && hostility.Name == enemyGuild.Name;
        if (hasDirectHostility == areHostile)
        {
            return;
        }

        if (areHostile && (allyGuild.Hostility is not null || enemyGuild.Hostility is not null))
        {
            this._logger.LogDebug("The guilds '{Ally}' and '{Enemy}' can't become hostile, because one of them already has another hostility.", allyGuild.Name, enemyGuild.Name);
            return;
        }

        await this.GuildServer.SetHostilityAsync(ally.Id, enemyLeaderGuildId, areHostile).ConfigureAwait(false);
        this._logger.LogInformation("The hostility between the camps of '{Ally}' and '{Enemy}' was {Change}.", allyGuild.Name, enemyGuild.Name, areHostile ? "created" : "removed");
    }

    /// <summary>
    /// Finds the master of a player's guild whose alliance the ally camp joins: the one which already
    /// leads the camp, otherwise the first one in the game which may lead an alliance.
    /// </summary>
    /// <param name="allyLeaderGuildId">The identifier of the guild which leads the ally camp, or 0.</param>
    /// <returns>The guild master, or <c>null</c> if none is in the game.</returns>
    public async ValueTask<Player?> FindAllyLeaderMasterAsync(uint allyLeaderGuildId)
    {
        var masters = (await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(player => player is not OfflinePlayer
                             && player.GuildStatus is { Position: GuildPosition.GuildMaster }
                             && player.PlayerState.CurrentState == PlayerState.EnteredWorld);
        foreach (var master in masters)
        {
            if (await this.CanLeadAlliesAsync(master, allyLeaderGuildId).ConfigureAwait(false))
            {
                return master;
            }
        }

        return null;
    }

    /// <summary>
    /// Determines whether the guild of the master leads the ally camp, or could do so.
    /// </summary>
    /// <param name="guildMaster">The guild master.</param>
    /// <param name="allyLeaderGuildId">The identifier of the guild which leads the ally camp, or 0.</param>
    /// <returns><c>true</c>, if the guilds of the ally camp may join the alliance of this guild; otherwise, <c>false</c>.</returns>
    public async ValueTask<bool> CanLeadAlliesAsync(Player guildMaster, uint allyLeaderGuildId)
    {
        if (guildMaster.GuildStatus is not { Position: GuildPosition.GuildMaster } guildStatus)
        {
            return false;
        }

        if (allyLeaderGuildId != 0)
        {
            return guildStatus.GuildId == allyLeaderGuildId;
        }

        var allianceMasterId = await this.GetAllianceMasterAsync(guildStatus.GuildId).ConfigureAwait(false);
        return allianceMasterId == 0 || allianceMasterId == guildStatus.GuildId;
    }

    /// <summary>
    /// Lets the guilds of the ally camp join the alliance of the player's guild, as far as they fit into it.
    /// </summary>
    /// <param name="guilds">The bot guilds.</param>
    /// <param name="guildMaster">The master of the player's guild.</param>
    /// <returns>The names of the guilds which joined.</returns>
    public async ValueTask<IReadOnlyList<string>> JoinAlliesAsync(IReadOnlyList<BotGuild> guilds, Player guildMaster)
    {
        var result = new List<string>();
        if (guildMaster.GuildStatus is not { Position: GuildPosition.GuildMaster } guildStatus)
        {
            return result;
        }

        var maximumSize = GetMaximumAllianceSize(guildMaster);
        foreach (var guild in guilds.Where(guild => guild.Camp == BotCamp.Ally))
        {
            if (this._camps.RefusedAlliances.Contains((guildStatus.GuildId, guild.Id))
                || await this.GetAllianceMasterAsync(guild.Id).ConfigureAwait(false) != 0)
            {
                continue;
            }

            if (!await this.HasFreePlaceAsync(guildStatus.GuildId, maximumSize).ConfigureAwait(false))
            {
                break;
            }

            if (await this.IsAllianceRefusedAsync(guildMaster, guild).ConfigureAwait(false))
            {
                // Asked once only, because the player gets a message each time.
                this._camps.RefusedAlliances.Add((guildStatus.GuildId, guild.Id));
                continue;
            }

            var allianceResult = await this.GuildServer.CreateAllianceAsync(guildStatus.GuildId, guild.Id).ConfigureAwait(false);
            if (allianceResult == AllianceCreationResult.Success)
            {
                result.Add(guild.Name);
            }
            else
            {
                this._logger.LogWarning("The guild '{Guild}' couldn't join the alliance of '{GuildMaster}': {Result}.", guild.Name, guildMaster.Name, allianceResult);
            }
        }

        return result;
    }

    /// <summary>
    /// Determines whether one more guild fits into the alliance of the guild.
    /// </summary>
    /// <param name="guildId">The identifier of the guild which leads the alliance, or could lead one.</param>
    /// <param name="guildMaster">The master of this guild.</param>
    /// <returns><c>true</c>, if there is a free place; otherwise, <c>false</c>.</returns>
    public ValueTask<bool> HasFreePlaceAsync(uint guildId, Player guildMaster)
        => this.HasFreePlaceAsync(guildId, GetMaximumAllianceSize(guildMaster));

    private static int GetMaximumAllianceSize(Player? guildMaster)
        => (int)(guildMaster?.Attributes?[Stats.MaximumAllianceSize] ?? 0);

    private async ValueTask<bool> HasFreePlaceAsync(uint guildId, int maximumSize)
    {
        // Like in the GuildRelationshipChangeAction, 0 means that there's no limit.
        var currentSize = (await this.GuildServer.GetAllianceGuildsAsync(guildId).ConfigureAwait(false)).Count;
        return maximumSize <= 0 || Math.Max(currentSize, 1) < maximumSize;
    }

    /// <summary>
    /// Gets the identifier of the guild which leads the alliance of the guild, or 0 if it's in none.
    /// </summary>
    private async ValueTask<uint> GetAllianceMasterAsync(uint guildId)
    {
        foreach (var guild in await this.GuildServer.GetAllianceGuildsAsync(guildId).ConfigureAwait(false))
        {
            if (await this.GuildServer.IsAllianceMasterAsync(guild.Id).ConfigureAwait(false))
            {
                return guild.Id;
            }
        }

        return 0;
    }

    private async ValueTask<Player?> FindGuildMasterAsync(uint guildId)
    {
        return (await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
            .FirstOrDefault(player => player.GuildStatus is { Position: GuildPosition.GuildMaster } guildStatus && guildStatus.GuildId == guildId);
    }

    private async ValueTask<bool> IsAllianceRefusedAsync(Player guildMaster, BotGuild guild)
    {
        if (this._gameContext.PlugInManager.GetPlugInPoint<IGuildRelationshipChangingPlugIn>() is not { } plugInPoint
            || await this.FindGuildMasterAsync(guild.Id).ConfigureAwait(false) is not { } botMaster)
        {
            return false;
        }

        var eventArgs = new CancelEventArgs();
        await plugInPoint.GuildRelationshipChangingAsync(guildMaster, botMaster, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join, eventArgs).ConfigureAwait(false);
        return eventArgs.Cancel;
    }
}
