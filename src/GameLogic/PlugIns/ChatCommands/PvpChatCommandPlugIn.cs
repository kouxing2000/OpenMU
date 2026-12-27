// <copyright file="PvpChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which switches the fights between players on or off, see <see cref="PvpSwitchPlugIn"/>.
/// </summary>
[Guid("1C95E7A3-D240-4F6B-8B7E-5A02C3D8F469")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PvpChatCommandPlugIn_Name), Description = nameof(PlugInResources.PvpChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(PvpChatCommandArgs), CharacterStatus.Normal)]
public class PvpChatCommandPlugIn : ChatCommandPlugInBase<PvpChatCommandArgs>
{
    private const string Command = "/pvp";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, PvpChatCommandArgs arguments)
    {
        if (player.GameContext.FeaturePlugIns.GetPlugIn<PvpSwitchPlugIn>() is not { } plugIn)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PvpSwitchNotAvailable)).ConfigureAwait(false);
            return;
        }

        var isEnabled = string.Equals(arguments.State, "on", StringComparison.OrdinalIgnoreCase);
        if (!isEnabled && !string.Equals(arguments.State, "off", StringComparison.OrdinalIgnoreCase))
        {
            // Any other word, e.g. "status", must not switch it off.
            await player.ShowLocalizedBlueMessageAsync(GetStateMessage(plugIn.IsPvpEnabled)).ConfigureAwait(false);
            return;
        }

        await plugIn.SwitchAsync(player.GameContext, isEnabled, player.Logger).ConfigureAwait(false);
        player.Logger.LogInformation("Player '{Player}' switched PvP {State}.", player.Name, isEnabled ? "on" : "off");
        await player.GameContext.ForEachPlayerAsync(p => p.ShowLocalizedBlueMessageAsync(GetStateMessage(isEnabled)).AsTask()).ConfigureAwait(false);
    }

    private static string GetStateMessage(bool isEnabled)
        => isEnabled ? nameof(PlayerMessage.PvpIsOn) : nameof(PlayerMessage.PvpIsOff);
}
