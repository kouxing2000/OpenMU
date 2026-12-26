// <copyright file="LeaderChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which makes the current character the master of the guild which leads the ally camp.
/// </summary>
[Guid("3E9A6D14-52BC-4F70-9B8E-D4A1C7630F25")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LeaderChatCommandPlugIn_Name), Description = nameof(PlugInResources.LeaderChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs), CharacterStatus.Normal)]
public class LeaderChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/leader";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <summary>
    /// Makes the player the leader of the ally camp, and tells how it went.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the player is the leader now.</returns>
    internal static async ValueTask<bool> TakeOverAsync(Player player)
    {
        if (player.GameContext is not IGameServerContext gameContext
            || gameContext.FeaturePlugIns.GetPlugIn<BotGuildPlugIn>() is not { } plugIn)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderNotAvailable)).ConfigureAwait(false);
            return false;
        }

        var (result, guildName) = await plugIn.TakeOverAllyLeadershipAsync(gameContext, player).ConfigureAwait(false);
        switch (result)
        {
            case AllyLeadershipResult.Success:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderAppointedFormat), player.Name, guildName).ConfigureAwait(false);
                await BringAlliesAsync(player, gameContext, plugIn).ConfigureAwait(false);
                break;
            case AllyLeadershipResult.IsLeaderAlready:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderAlreadyFormat), player.Name).ConfigureAwait(false);
                await BringAlliesAsync(player, gameContext, plugIn).ConfigureAwait(false);
                break;
            case AllyLeadershipResult.IsMasterOfOtherGuild:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderOtherGuildFormat), guildName).ConfigureAwait(false);
                break;
            case AllyLeadershipResult.IsAtWar:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderAtWar)).ConfigureAwait(false);
                break;
            case AllyLeadershipResult.NotAvailable:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderNotAvailable)).ConfigureAwait(false);
                break;
            case AllyLeadershipResult.Failed:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotLeaderFailed)).ConfigureAwait(false);
                break;
            default:
                // The plugin which denied it already told the reason.
                break;
        }

        return result is AllyLeadershipResult.Success or AllyLeadershipResult.IsLeaderAlready;
    }

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
        => await TakeOverAsync(player).ConfigureAwait(false);

    /// <summary>
    /// Lets the bot guilds of the ally camp join right away, instead of with the next regular check.
    /// </summary>
    private static async ValueTask BringAlliesAsync(Player player, IGameServerContext gameContext, BotGuildPlugIn plugIn)
    {
        var camps = plugIn.GetCamps(gameContext);
        if (camps.AllyLeaderGuildId != 0 && camps.AllyLeaderGuildId != player.GuildStatus?.GuildId)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotCampFollowsOtherGuild)).ConfigureAwait(false);
            return;
        }

        if (plugIn.Configuration?.JoinPlayerAlliance != false
            && await plugIn.JoinAlliesAsync(gameContext, player, player.Logger).ConfigureAwait(false) is { Count: > 0 } newAllies)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotGuildsJoinedAllianceFormat), string.Join(", ", newAllies)).ConfigureAwait(false);
        }
    }
}
