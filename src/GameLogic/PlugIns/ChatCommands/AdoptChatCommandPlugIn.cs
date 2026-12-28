// <copyright file="AdoptChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using MUnique.OpenMU.GameLogic.Bots.Teammates;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which makes a bot of the party the teammate of the player, see <see cref="AiTeammatePlugIn"/>.
/// </summary>
[Guid("D2A6F0B3-7E14-4958-8C6D-51B9E37A04CF")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AdoptChatCommandPlugIn_Name), Description = nameof(PlugInResources.AdoptChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(AdoptChatCommandArgs), CharacterStatus.Normal)]
public class AdoptChatCommandPlugIn : ChatCommandPlugInBase<AdoptChatCommandArgs>
{
    private const string Command = "/adopt";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, AdoptChatCommandArgs arguments)
    {
        if (AiTeammatePlugIn.Get(player.GameContext) is not { } teammates)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptNotActive)).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(arguments.BotName))
        {
            await ShowStatusAsync(player, teammates).ConfigureAwait(false);
        }
        else if (string.Equals(arguments.BotName, "off", StringComparison.OrdinalIgnoreCase))
        {
            if (await teammates.LeaveAsync(player).ConfigureAwait(false) is { } profile)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptEndedFormat), profile.TeammateName).ConfigureAwait(false);
            }
            else
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptNone)).ConfigureAwait(false);
            }
        }
        else
        {
            await AdoptAsync(player, teammates, arguments.BotName, arguments.OldFriendName).ConfigureAwait(false);
        }
    }

    private static async ValueTask AdoptAsync(Player player, AiTeammatePlugIn teammates, string botName, string? oldFriendName)
    {
        OldFriend? oldFriend = null;
        if (!string.IsNullOrWhiteSpace(oldFriendName))
        {
            try
            {
                oldFriend = await teammates.FindOldFriendAsync(player, oldFriendName).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogWarning(ex, "The brain of the teammates couldn't be asked for an old friend.");
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptBrainMissingFormat), teammates.CurrentConfiguration.BrainAddress).ConfigureAwait(false);
                return;
            }

            if (oldFriend is null)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptOldFriendUnknownFormat), oldFriendName).ConfigureAwait(false);
                return;
            }
        }

        if (await teammates.AdoptAsync(player, botName, oldFriend).ConfigureAwait(false) is not { } teammate)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptNotInPartyFormat), botName).ConfigureAwait(false);
        }
        else if (oldFriend is not null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptOldFriendFormat), teammate.Name, oldFriend.Name).ConfigureAwait(false);
        }
        else
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptDoneFormat), teammate.Name).ConfigureAwait(false);
        }
    }

    private static async ValueTask ShowStatusAsync(Player player, AiTeammatePlugIn teammates)
    {
        if (await teammates.GetTeammateAsync(player).ConfigureAwait(false) is { } mind)
        {
            var memory = await mind.GetMemoryAsync().ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptStatusFormat), mind.Profile.TeammateName, memory.Count).ConfigureAwait(false);
            if (mind.Profile.OldFriendName.Length > 0)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptOldFriendStatusFormat), mind.Profile.TeammateName, mind.Profile.OldFriendName).ConfigureAwait(false);
            }
        }
        else
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptNone)).ConfigureAwait(false);
        }

        var address = teammates.CurrentConfiguration.BrainAddress;
        var isReachable = await teammates.CheckBrainAsync(player.Logger).ConfigureAwait(false);
        await player.ShowLocalizedBlueMessageAsync(isReachable ? nameof(PlayerMessage.AdoptBrainReachableFormat) : nameof(PlayerMessage.AdoptBrainMissingFormat), address).ConfigureAwait(false);
    }
}
