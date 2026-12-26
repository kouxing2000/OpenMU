// <copyright file="AllyLeadership.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.ComponentModel;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Makes a player the master of the one guild which leads the ally camp
/// (see <see cref="BotGuildConfiguration.PlayerGuildName"/>), so that somebody can lead the camp with
/// each of the own characters in turn.
/// </summary>
/// <remarks>
/// The guild stays the same, and with it its alliance: only the master changes. The previous one remains
/// as a normal member and doesn't have to be in the game.
/// </remarks>
internal sealed class AllyLeadership
{
    private readonly IGameServerContext _gameContext;
    private readonly BotCamps _camps;
    private readonly BotGuildConfiguration _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="AllyLeadership"/> class.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="camps">The camps.</param>
    /// <param name="configuration">The configuration.</param>
    public AllyLeadership(IGameServerContext gameContext, BotCamps camps, BotGuildConfiguration configuration)
    {
        this._gameContext = gameContext;
        this._camps = camps;
        this._configuration = configuration;
    }

    private IGuildServer GuildServer => this._gameContext.GuildServer;

    /// <summary>
    /// Makes the player the master of the guild. It's founded when it doesn't exist yet. A player who is
    /// a normal member of another guild leaves that one.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The result, and the name of the guild in question.</returns>
    public async ValueTask<(AllyLeadershipResult Result, string GuildName)> TakeOverAsync(Player player)
    {
        if (this._configuration.GetPlayerGuildName() is not { } guildName || player.SelectedCharacter is not { } character)
        {
            return (AllyLeadershipResult.NotAvailable, string.Empty);
        }

        using var membershipLock = await this._camps.MembershipLock.LockAsync().ConfigureAwait(false);
        var guildId = await BotGuildFounder.FindGuildIdAsync(this.GuildServer, guildName).ConfigureAwait(false);
        if (player.GuildStatus is { Position: GuildPosition.GuildMaster } ownGuild)
        {
            return ownGuild.GuildId == guildId
                ? (AllyLeadershipResult.IsLeaderAlready, guildName)
                : (AllyLeadershipResult.IsMasterOfOtherGuild, (await this.GuildServer.GetGuildAsync(ownGuild.GuildId).ConfigureAwait(false))?.Name ?? string.Empty);
        }

        var members = guildId is null ? [] : await this.GetMembersInGameAsync(guildId.Value).ConfigureAwait(false);
        if (player.GuildWarContext is not null || members.Any(member => member.GuildWarContext is not null || BotWarRules.IsAtWar(member)))
        {
            return (AllyLeadershipResult.IsAtWar, guildName);
        }

        if (guildId is null)
        {
            return (await this.FoundAsync(player, character, guildName).ConfigureAwait(false), guildName);
        }

        if (player.GuildStatus?.GuildId != guildId)
        {
            if (members.FirstOrDefault(member => member.GuildStatus?.Position == GuildPosition.GuildMaster) is { } master
                && await GuildRequestAction.IsGuildJoinDeniedAsync(player, master).ConfigureAwait(false))
            {
                return (AllyLeadershipResult.Denied, guildName);
            }

            await this.LeaveGuildAsync(player, character).ConfigureAwait(false);
            await this.GuildServer.CreateGuildMemberAsync(guildId.Value, character.Id, character.Name, GuildPosition.NormalMember, this._gameContext.Id).ConfigureAwait(false);
        }

        return await this.GuildServer.TransferLeadershipAsync(guildId.Value, character.Name).ConfigureAwait(false)
            ? (AllyLeadershipResult.Success, guildName)
            : (AllyLeadershipResult.Failed, guildName);
    }

    private async ValueTask<AllyLeadershipResult> FoundAsync(Player player, Character character, string guildName)
    {
        if (this._gameContext.PlugInManager.GetPlugInPoint<IGuildCreatingPlugIn>() is { } plugInPoint)
        {
            var eventArgs = new CancelEventArgs();
            await plugInPoint.GuildCreatingAsync(player, eventArgs).ConfigureAwait(false);
            if (eventArgs.Cancel)
            {
                return AllyLeadershipResult.Denied;
            }
        }

        await this.LeaveGuildAsync(player, character).ConfigureAwait(false);
        return await this.GuildServer.CreateGuildAsync(guildName, character.Name, character.Id, BotGuildEmblem.Create(guildName), this._gameContext.Id).ConfigureAwait(false)
            ? AllyLeadershipResult.Success
            : AllyLeadershipResult.Failed;
    }

    /// <summary>
    /// Lets the player leave the guild in which it's a normal member. It's never called for a guild
    /// master, because that would disband the guild.
    /// </summary>
    private async ValueTask LeaveGuildAsync(Player player, Character character)
    {
        if (player.GuildStatus is { } guildStatus)
        {
            await this.GuildServer.KickMemberAsync(guildStatus.GuildId, character.Name).ConfigureAwait(false);
        }
    }

    private async ValueTask<List<Player>> GetMembersInGameAsync(uint guildId)
        => (await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(player => player.GuildStatus?.GuildId == guildId)
            .ToList();
}
