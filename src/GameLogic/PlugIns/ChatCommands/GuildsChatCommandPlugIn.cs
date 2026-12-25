// <copyright file="GuildsChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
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

        var membersByGuild = (await BotGuildFounder.GetBotsAsync(player.GameContext).ConfigureAwait(false))
            .ToLookup(bot => bot.GuildStatus?.GuildId ?? 0);
        foreach (var guild in camps.Guilds)
        {
            var members = membersByGuild[guild.Id].ToList();
            await player.ShowLocalizedBlueMessageAsync(
                guild.Camp == BotCamp.Ally ? nameof(PlayerMessage.BotGuildAllyFormat) : nameof(PlayerMessage.BotGuildEnemyFormat),
                guild.Name,
                guild.MasterName,
                members.Count,
                members.Count == 0 ? 0 : (int)Math.Round(members.Average(member => member.Level))).ConfigureAwait(false);
        }
    }
}
