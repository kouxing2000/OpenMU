// <copyright file="GuildsChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which lists the guilds of the bots.
/// </summary>
[Guid("5D0E7B92-3C41-4A6F-8E15-B2964F7A0D38")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildsChatCommandPlugIn_Name), Description = nameof(PlugInResources.GuildsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs), CharacterStatus.Normal)]
public class GuildsChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/guilds";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (BotCamps.Get(player.GameContext) is not { Guilds.Count: > 0 } camps)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildsNone)).ConfigureAwait(false);
            return;
        }

        var bots = await BotGuildFounder.GetBotsAsync(player.GameContext).ConfigureAwait(false);
        var population = BotPopulation.Get(player.GameContext);
        foreach (var guild in camps.Guilds)
        {
            var levels = population is null
                ? bots.Where(bot => bot.GuildStatus?.GuildId == guild.Id).Select(bot => bot.Level).ToList()
                : await population.GetGuildLevelsAsync(guild.Id).ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(
                guild.Camp == BotCamp.Ally ? nameof(PlayerMessage.BotGuildAllyFormat) : nameof(PlayerMessage.BotGuildEnemyFormat),
                guild.Name,
                guild.MasterName,
                guild.MemberCount,
                levels.Count == 0 ? 0 : (int)Math.Round(levels.Average())).ConfigureAwait(false);
        }

        // The chat only shows the last few lines, so the most important one is at the end.
        await ShowLeaderAsync(player, camps).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows which guild leads the alliance of the ally camp, and who its master is.
    /// </summary>
    private static async ValueTask ShowLeaderAsync(Player player, BotCamps camps)
    {
        if (camps.AllyLeaderGuildId != 0
            && player.GameContext is IGameServerContext { GuildServer: { } guildServer }
            && await guildServer.GetGuildAsync(camps.AllyLeaderGuildId).ConfigureAwait(false) is { } guild)
        {
            var members = await guildServer.GetGuildListAsync(camps.AllyLeaderGuildId).ConfigureAwait(false);
            var master = members.FirstOrDefault(member => member.PlayerPosition == GuildPosition.GuildMaster);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderGuildFormat), guild.Name, master?.PlayerName ?? "-", members.Count).ConfigureAwait(false);
        }
        else
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderNone)).ConfigureAwait(false);
        }
    }
}
