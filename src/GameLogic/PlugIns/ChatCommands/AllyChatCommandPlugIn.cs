// <copyright file="AllyChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.GameLogic.Views.Guild;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which asks the bot guilds of the ally camp to join the alliance of the player's guild.
/// </summary>
[Guid("0B7D3E58-F16A-4C92-9D47-A3E85C2106BF")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AllyChatCommandPlugIn_Name), Description = nameof(PlugInResources.AllyChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(AllyChatCommandArgs), CharacterStatus.Normal)]
public class AllyChatCommandPlugIn : ChatCommandPlugInBase<AllyChatCommandArgs>
{
    private const string Command = "/ally";

    private readonly GuildRelationshipChangeAction _action = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, AllyChatCommandArgs arguments)
    {
        if (player.GuildStatus is not { Position: GuildPosition.GuildMaster } guildStatus)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildCommandNeedsGuildMaster)).ConfigureAwait(false);
            return;
        }

        if (player.GameContext is not IGameServerContext gameContext
            || gameContext.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>() is not { } plugIn
            || plugIn.GetCamps(gameContext) is not { Guilds.Count: > 0 } camps)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildsNone)).ConfigureAwait(false);
            return;
        }

        if (camps.AllyLeaderGuildId != 0 && camps.AllyLeaderGuildId != guildStatus.GuildId)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotCampFollowsOtherGuild)).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(arguments.GuildName))
        {
            var newAllies = await plugIn.JoinAlliesAsync(gameContext, player, player.Logger).ConfigureAwait(false);
            if (newAllies.Count > 0)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildsJoinedAllianceFormat), string.Join(", ", newAllies)).ConfigureAwait(false);
            }
            else
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildsNoneJoinedAlliance)).ConfigureAwait(false);
            }

            return;
        }

        if (camps.FindGuild(arguments.GuildName) is not { } guild)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildUnknownFormat), arguments.GuildName).ConfigureAwait(false);
            return;
        }

        if (guild.Camp == BotCamp.Enemy)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildIsEnemyFormat), guild.Name).ConfigureAwait(false);
            return;
        }

        var guildMaster = (await BotGuildFounder.GetBotsAsync(gameContext).ConfigureAwait(false))
            .FirstOrDefault(bot => bot.GuildStatus is { Position: GuildPosition.GuildMaster } botGuild && botGuild.GuildId == guild.Id);
        if (guildMaster is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildMasterOfflineFormat), guild.Name).ConfigureAwait(false);
            return;
        }

        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildAskedFormat), guild.Name).ConfigureAwait(false);
        await this._action.RequestAsync(player, guildMaster, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join).ConfigureAwait(false);
    }
}
