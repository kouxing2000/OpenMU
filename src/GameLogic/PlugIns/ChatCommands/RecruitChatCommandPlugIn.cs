// <copyright file="RecruitChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which takes a bot of the ally camp into the guild of the player.
/// </summary>
[Guid("C81F4A36-97D2-4E0B-A5C3-6E1B80D92F47")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RecruitChatCommandPlugIn_Name), Description = nameof(PlugInResources.RecruitChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(RecruitChatCommandArgs), CharacterStatus.Normal)]
public class RecruitChatCommandPlugIn : ChatCommandPlugInBase<RecruitChatCommandArgs>
{
    private const string Command = "/recruit";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, RecruitChatCommandArgs arguments)
    {
        if (player.GuildStatus is not { Position: GuildPosition.GuildMaster })
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildCommandNeedsGuildMaster)).ConfigureAwait(false);
            return;
        }

        if (player.GameContext is not IGameServerContext gameContext
            || BotCamps.Get(gameContext) is not { Guilds.Count: > 0 } camps)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildsNone)).ConfigureAwait(false);
            return;
        }

        var (result, bot) = await new BotGuildRecruiter(gameContext, camps).RecruitAsync(player, arguments.BotName).ConfigureAwait(false);
        var name = bot?.Name ?? arguments.BotName ?? string.Empty;
        switch (result)
        {
            case BotRecruitmentResult.Success:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotRecruitedFormat), name).ConfigureAwait(false);
                break;
            case BotRecruitmentResult.NotFound when string.IsNullOrWhiteSpace(arguments.BotName):
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotRecruitNobodyLeft)).ConfigureAwait(false);
                break;
            case BotRecruitmentResult.NotFound:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotRecruitNotFoundFormat), name).ConfigureAwait(false);
                break;
            case BotRecruitmentResult.IsEnemy:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotRecruitEnemyFormat), name).ConfigureAwait(false);
                break;
            case BotRecruitmentResult.IsGuildMaster:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotRecruitGuildMasterFormat), name).ConfigureAwait(false);
                break;
            case BotRecruitmentResult.IsMember:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotRecruitIsMemberFormat), name).ConfigureAwait(false);
                break;
            case BotRecruitmentResult.IsAtWar:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotRecruitAtWarFormat), name).ConfigureAwait(false);
                break;
            case BotRecruitmentResult.CampIsTaken:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotCampFollowsOtherGuild)).ConfigureAwait(false);
                break;
            default:
                // The plugin which denied it already told the reason.
                break;
        }
    }
}
