// <copyright file="BotGuildRecruiter.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Moves a bot of the ally camp from its bot guild into the guild of a player.
/// </summary>
internal sealed class BotGuildRecruiter
{
    private readonly IGameServerContext _gameContext;
    private readonly BotCamps _camps;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotGuildRecruiter"/> class.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="camps">The camps.</param>
    public BotGuildRecruiter(IGameServerContext gameContext, BotCamps camps)
    {
        this._gameContext = gameContext;
        this._camps = camps;
    }

    /// <summary>
    /// Takes a bot into the guild of the player.
    /// </summary>
    /// <param name="guildMaster">The player, who has to be a guild master.</param>
    /// <param name="botName">The name of the bot; if it's empty, the most suitable one is taken: from the
    /// own party, otherwise the closest one on the same map, otherwise the one with the most similar level.</param>
    /// <returns>The result, and the bot in question.</returns>
    public async ValueTask<(BotRecruitmentResult Result, OfflinePlayer? Bot)> RecruitAsync(Player guildMaster, string? botName)
    {
        using var membershipLock = await this._camps.MembershipLock.LockAsync().ConfigureAwait(false);
        if (guildMaster.GuildStatus is not { Position: GuildPosition.GuildMaster } ownGuild)
        {
            return (BotRecruitmentResult.Denied, null);
        }

        if (this._camps.AllyLeaderGuildId != 0 && this._camps.AllyLeaderGuildId != ownGuild.GuildId)
        {
            return (BotRecruitmentResult.CampIsTaken, null);
        }

        await this.BringBotAsync(guildMaster, botName).ConfigureAwait(false);
        var bots = await BotGuildFounder.GetBotsAsync(this._gameContext).ConfigureAwait(false);
        var bot = string.IsNullOrWhiteSpace(botName)
            ? this.FindMostSuitable(bots, guildMaster, ownGuild.GuildId)
            : bots.FirstOrDefault(b => string.Equals(b.Name, botName, StringComparison.OrdinalIgnoreCase));
        if (bot is null)
        {
            return (BotRecruitmentResult.NotFound, null);
        }

        var result = this.Check(bot, ownGuild.GuildId);
        if (result != BotRecruitmentResult.Success)
        {
            return (result, bot);
        }

        if (await GuildRequestAction.IsGuildJoinDeniedAsync(bot, guildMaster).ConfigureAwait(false))
        {
            return (BotRecruitmentResult.Denied, bot);
        }

        var character = bot.SelectedCharacter!;
        await this._gameContext.GuildServer.KickMemberAsync(bot.GuildStatus!.GuildId, character.Name).ConfigureAwait(false);
        await this._gameContext.GuildServer.CreateGuildMemberAsync(ownGuild.GuildId, character.Id, character.Name, GuildPosition.NormalMember, this._gameContext.Id).ConfigureAwait(false);
        return (BotRecruitmentResult.Success, bot);
    }

    /// <summary>
    /// Brings the wanted bot into the game, or if it's up to us, the ally with the most similar level.
    /// </summary>
    private async ValueTask BringBotAsync(Player guildMaster, string? botName)
    {
        if (BotPopulation.Get(this._gameContext) is not { } population)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(botName))
        {
            await population.BringByNameAsync(botName).ConfigureAwait(false);
            return;
        }

        var guilds = this._camps.GetGuilds(BotCamp.Ally).Select(guild => guild.Id).ToList();
        await population.BringGuildMembersAsync(guilds, 1, entry => (entry.GuildPosition == GuildPosition.GuildMaster, Math.Abs(entry.Level - guildMaster.Level))).ConfigureAwait(false);
    }

    private BotRecruitmentResult Check(OfflinePlayer bot, uint ownGuildId)
    {
        if (bot.GuildStatus is not { } guildStatus)
        {
            return BotRecruitmentResult.NotFound;
        }

        if (guildStatus.GuildId == ownGuildId)
        {
            return BotRecruitmentResult.IsMember;
        }

        return this._camps.GetCamp(guildStatus.GuildId) switch
        {
            BotCamp.Enemy => BotRecruitmentResult.IsEnemy,
            null => BotRecruitmentResult.NotFound,
            _ when guildStatus.Position == GuildPosition.GuildMaster => BotRecruitmentResult.IsGuildMaster,
            _ when bot.GuildWarContext is not null || BotWarRules.IsAtWar(bot) => BotRecruitmentResult.IsAtWar,
            _ => BotRecruitmentResult.Success,
        };
    }

    private OfflinePlayer? FindMostSuitable(IEnumerable<OfflinePlayer> bots, Player guildMaster, uint ownGuildId)
    {
        return bots
            .Where(bot => this.Check(bot, ownGuildId) == BotRecruitmentResult.Success)
            .OrderByDescending(bot => bot.Party is { } party && ReferenceEquals(party, guildMaster.Party))
            .ThenBy(bot => ReferenceEquals(bot.CurrentMap, guildMaster.CurrentMap) ? bot.GetDistanceTo(guildMaster.Position) : double.MaxValue)
            .ThenBy(bot => Math.Abs(bot.Level - guildMaster.Level))
            .FirstOrDefault();
    }
}
