// <copyright file="GatherChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which calls all bots of the game server to the map of the player.
/// </summary>
[Guid("7F42C6D1-0E9B-4B35-8A64-D1935BE07C2A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GatherChatCommandPlugIn_Name), Description = nameof(PlugInResources.GatherChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(GatherChatCommandArgs), CharacterStatus.Normal)]
public class GatherChatCommandPlugIn : ChatCommandPlugInBase<GatherChatCommandArgs>
{
    private const string Command = "/gather";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, GatherChatCommandArgs arguments)
    {
        if (BotFeaturePlugIn.GetGatheringHandler(player.GameContext) is not { } handler)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsNoneToGather)).ConfigureAwait(false);
            return;
        }

        if (string.Equals(arguments.Action, "off", StringComparison.OrdinalIgnoreCase))
        {
            await ReleaseAsync(player, handler).ConfigureAwait(false);
            return;
        }

        var result = await handler.GatherAsync(player, DateTime.UtcNow).ConfigureAwait(false);
        var stayBehind = result.AtWar + result.InPlayerParty + result.Busy;
        if (!result.IsPossible)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsCannotGatherHere)).ConfigureAwait(false);
            return;
        }

        if (result.Coming + stayBehind == 0)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsNoneToGather)).ConfigureAwait(false);
            return;
        }

        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsGatheringFormat), result.Coming).ConfigureAwait(false);
        if (stayBehind > 0)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsStayBehindFormat), stayBehind, result.AtWar, result.InPlayerParty, result.Busy).ConfigureAwait(false);
        }
    }

    private static async ValueTask ReleaseAsync(Player player, BotGatheringHandler handler)
    {
        if (!await handler.ReleaseAsync().ConfigureAwait(false))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsWereNotCalled)).ConfigureAwait(false);
        }
        else if (BotFeaturePlugIn.GetConfiguration(player.GameContext) is { FollowMode: not BotFollowMode.Off })
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsReleasedButFollow)).ConfigureAwait(false);
        }
        else
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsReleased)).ConfigureAwait(false);
        }
    }
}
