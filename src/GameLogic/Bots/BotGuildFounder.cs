// <copyright file="BotGuildFounder.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.ComponentModel;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Founds the guilds of the two camps and gives every bot without a guild a place in one of them.
/// </summary>
/// <remarks>
/// It runs again and again. The guilds are recognized by their names, so nothing is founded twice -
/// neither after a restart, nor when a master is offline for a moment.
/// </remarks>
internal sealed class BotGuildFounder
{
    /// <summary>
    /// The level which a character needs to found a guild, like for a player at the guild master NPC.
    /// </summary>
    internal const int MinimumMasterLevel = 100;

    private readonly IGameServerContext _gameContext;
    private readonly BotCamps _camps;
    private readonly BotGuildConfiguration _configuration;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotGuildFounder"/> class.
    /// </summary>
    /// <param name="gameContext">The context of the game server.</param>
    /// <param name="camps">The known camps.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="logger">The logger.</param>
    public BotGuildFounder(IGameServerContext gameContext, BotCamps camps, BotGuildConfiguration configuration, ILogger logger)
    {
        this._gameContext = gameContext;
        this._camps = camps;
        this._configuration = configuration;
        this._logger = logger;
    }

    private IGuildServer GuildServer => this._gameContext.GuildServer;

    /// <summary>
    /// Gets the bots which are in the game.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The bots.</returns>
    public static async ValueTask<List<OfflinePlayer>> GetBotsAsync(IGameContext gameContext)
    {
        return (await gameContext.GetPlayersAsync().ConfigureAwait(false))
            .OfType<OfflinePlayer>()
            .Where(bot => bot.Account?.IsBot == true
                          && bot.SelectedCharacter is not null
                          && bot.Attributes is not null
                          && !bot.PlayerState.CurrentState.IsDisconnectedOrFinished())
            .ToList();
    }

    /// <summary>
    /// Finds a guild by its name, also when none of its members is in the game.
    /// </summary>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="name">The name of the guild.</param>
    /// <returns>The identifier of the guild, or <c>null</c> if it doesn't exist.</returns>
    public static async ValueTask<uint?> FindGuildIdAsync(IGuildServer guildServer, string name)
    {
        if (await guildServer.GetGuildIdByNameAsync(name).ConfigureAwait(false) is var loadedGuildId and not 0)
        {
            return loadedGuildId;
        }

        if (await guildServer.GetPersistentGuildIdByNameAsync(name).ConfigureAwait(false) is not { } persistentId)
        {
            return null;
        }

        return await guildServer.GetGuildIdAsync(persistentId).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds the existing guilds of the camps, founds the missing ones and assigns the bots without a guild.
    /// </summary>
    /// <param name="serverIndex">The zero-based position of this game server among all of them.</param>
    /// <param name="serverCount">The number of game servers.</param>
    /// <returns>The bot guilds of this game server.</returns>
    public async ValueTask<IReadOnlyList<BotGuild>> EnsureGuildsAsync(int serverIndex, int serverCount)
    {
        using var membershipLock = await this._camps.MembershipLock.LockAsync().ConfigureAwait(false);
        var bots = await GetBotsAsync(this._gameContext).ConfigureAwait(false);
        var freeNames = new Dictionary<BotCamp, Queue<string>>();
        var guilds = new List<BotGuild>();
        foreach (var camp in Enum.GetValues<BotCamp>())
        {
            freeNames[camp] = new Queue<string>();
            var names = this._configuration.GetGuildNames(camp).Where((_, index) => index % serverCount == serverIndex);
            foreach (var name in names)
            {
                if (await FindGuildIdAsync(this.GuildServer, name).ConfigureAwait(false) is not { } guildId)
                {
                    freeNames[camp].Enqueue(name);
                }
                else if (await this.GetBotGuildAsync(guildId, name, camp, bots).ConfigureAwait(false) is { } guild)
                {
                    guilds.Add(guild);
                }
                else
                {
                    // The name belongs to the guild of a player, so it's neither used nor free.
                }
            }
        }

        var newBots = await this.GetBotsWithoutGuildAsync(bots).ConfigureAwait(false);
        if (newBots.Count == 0)
        {
            return guilds;
        }

        var allyGuilds = guilds.Where(guild => guild.Camp == BotCamp.Ally).ToList();
        var enemyGuilds = guilds.Where(guild => guild.Camp == BotCamp.Enemy).ToList();
        var recruitedBots = this._camps.AllyLeaderGuildId == 0 ? 0 : bots.Count(bot => bot.GuildStatus?.GuildId == this._camps.AllyLeaderGuildId);
        var (newAllies, newEnemies) = BotGuildPlanner.SplitIntoCamps(
            newBots,
            bot => bot.Level,
            allyGuilds.Sum(guild => guild.MemberCount) + recruitedBots,
            enemyGuilds.Sum(guild => guild.MemberCount));
        var allyMasters = await this.GetPossibleMastersAsync(newAllies, freeNames[BotCamp.Ally].Count).ConfigureAwait(false);
        var enemyMasters = await this.GetPossibleMastersAsync(newEnemies, freeNames[BotCamp.Enemy].Count).ConfigureAwait(false);
        var guildsPerCamp = BotGuildPlanner.GetGuildsPerCamp(
            this._configuration.GuildsPerCamp,
            allyGuilds.Count,
            Math.Min(allyMasters.Count, freeNames[BotCamp.Ally].Count),
            enemyGuilds.Count,
            Math.Min(enemyMasters.Count, freeNames[BotCamp.Enemy].Count));

        await this.FillCampAsync(BotCamp.Ally, allyGuilds, guildsPerCamp, freeNames[BotCamp.Ally], newAllies, allyMasters, bots).ConfigureAwait(false);
        await this.FillCampAsync(BotCamp.Enemy, enemyGuilds, guildsPerCamp, freeNames[BotCamp.Enemy], newEnemies, enemyMasters, bots).ConfigureAwait(false);
        return [.. allyGuilds, .. enemyGuilds];
    }

    private async ValueTask FillCampAsync(BotCamp camp, List<BotGuild> guilds, int guildCount, Queue<string> freeNames, List<OfflinePlayer> newBots, IReadOnlyList<OfflinePlayer> possibleMasters, List<OfflinePlayer> allBots)
    {
        foreach (var master in BotGuildPlanner.PickMasters(possibleMasters, guildCount - guilds.Count))
        {
            if (await this.FoundGuildAsync(freeNames.Dequeue(), camp, master).ConfigureAwait(false) is { } guild)
            {
                guilds.Add(guild);
                newBots.Remove(master);
            }
        }

        if (guilds.Count == 0)
        {
            this._logger.LogDebug("No bot of the {Camp} camp can found a guild, so {Count} bot(s) stay without one.", camp, newBots.Count);
            return;
        }

        var seats = BotGuildPlanner.GetNewMembersPerGuild(guilds.Select(guild => guild.MemberCount).ToList(), newBots.Count);

        // The strongest bots join the guild of the strongest master and so on, so that the player meets
        // stronger and weaker guilds.
        var masters = guilds.ToDictionary(guild => guild.Id, guild => allBots.FirstOrDefault(bot => bot.Name == guild.MasterName));
        var nextBot = 0;
        foreach (var index in Enumerable.Range(0, guilds.Count).OrderByDescending(index => masters[guilds[index].Id]?.Level ?? 0))
        {
            var guild = guilds[index];
            for (var seat = 0; seat < seats[index]; seat++, nextBot++)
            {
                await this.AddMemberAsync(guild, masters[guild.Id], newBots[nextBot]).ConfigureAwait(false);
            }

            guilds[index] = guild with { MemberCount = (await this.GuildServer.GetGuildListAsync(guild.Id).ConfigureAwait(false)).Count };
        }
    }

    private async ValueTask<BotGuild?> FoundGuildAsync(string name, BotCamp camp, OfflinePlayer master)
    {
        if (master.SelectedCharacter is not { } character
            || !await this.GuildServer.CreateGuildAsync(name, character.Name, character.Id, BotGuildEmblem.Create(name), this._gameContext.Id).ConfigureAwait(false)
            || master.GuildStatus is not { } guildStatus)
        {
            this._logger.LogWarning("The bot '{Bot}' couldn't found the guild '{Guild}'.", master.Name, name);
            return null;
        }

        this._logger.LogInformation("The bot '{Bot}' founded the guild '{Guild}' of the {Camp} camp.", master.Name, name, camp);
        return new BotGuild(guildStatus.GuildId, name, camp, character.Name, 1);
    }

    private async ValueTask AddMemberAsync(BotGuild guild, OfflinePlayer? master, OfflinePlayer bot)
    {
        if (bot.SelectedCharacter is not { } character
            || (master is not null && await GuildRequestAction.IsGuildJoinDeniedAsync(bot, master).ConfigureAwait(false)))
        {
            return;
        }

        await this.GuildServer.CreateGuildMemberAsync(guild.Id, character.Id, character.Name, GuildPosition.NormalMember, this._gameContext.Id).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the bot guild, or <c>null</c> if the guild is led by a player.
    /// </summary>
    private async ValueTask<BotGuild?> GetBotGuildAsync(uint guildId, string name, BotCamp camp, List<OfflinePlayer> bots)
    {
        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        if (members.FirstOrDefault(member => member.PlayerPosition == GuildPosition.GuildMaster)?.PlayerName is not { } masterName)
        {
            return null;
        }

        var isKnown = this._camps.Guilds.Any(guild => guild.Id == guildId && guild.MasterName == masterName);
        if (!isKnown
            && bots.All(bot => bot.Name != masterName)
            && !await this.IsBotAsync(masterName).ConfigureAwait(false))
        {
            return null;
        }

        return new BotGuild(guildId, name, camp, masterName, members.Count);
    }

    /// <summary>
    /// Determines whether the character is a bot, also when it's not in the game at the moment.
    /// </summary>
    private async ValueTask<bool> IsBotAsync(string characterName)
    {
        using var context = this._gameContext.PersistenceContextProvider.CreateNewPlayerContext(this._gameContext.Configuration);
        return await context.GetAccountByCharacterNameAsync(characterName).ConfigureAwait(false) is { IsBot: true };
    }

    /// <summary>
    /// Gets the bots without a guild. The guild server is asked, too, because a bot which just entered the
    /// game doesn't know its guild yet.
    /// </summary>
    private async ValueTask<List<OfflinePlayer>> GetBotsWithoutGuildAsync(List<OfflinePlayer> bots)
    {
        var result = new List<OfflinePlayer>();
        foreach (var bot in bots.Where(bot => bot.GuildStatus is null && !BotCompanions.IsCompanion(bot)).OrderBy(bot => bot.Name, StringComparer.Ordinal))
        {
            if (bot.SelectedCharacter is { } character
                && await this.GuildServer.GetGuildPositionAsync(character.Id).ConfigureAwait(false) == GuildPosition.Undefined)
            {
                result.Add(bot);
            }
        }

        return result;
    }

    private async ValueTask<IReadOnlyList<OfflinePlayer>> GetPossibleMastersAsync(List<OfflinePlayer> bots, int freeNameCount)
    {
        if (freeNameCount == 0)
        {
            return [];
        }

        var result = new List<OfflinePlayer>();
        foreach (var bot in bots.Where(bot => bot.Level >= MinimumMasterLevel).OrderByDescending(bot => bot.Level))
        {
            if (this._gameContext.PlugInManager.GetPlugInPoint<IGuildCreatingPlugIn>() is { } plugInPoint)
            {
                var eventArgs = new CancelEventArgs();
                await plugInPoint.GuildCreatingAsync(bot, eventArgs).ConfigureAwait(false);
                if (eventArgs.Cancel)
                {
                    continue;
                }
            }

            result.Add(bot);
        }

        return result;
    }
}
