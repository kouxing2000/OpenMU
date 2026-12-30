// <copyright file="LookChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.GameLogic.Views.Inventory;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which shows the equipment, the level and the stats of another player.
/// </summary>
[Guid("C1D0A7F2-3E58-4B96-8A41-7D2F90B6E513")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LookChatCommandPlugIn_Name), Description = nameof(PlugInResources.LookChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(LookChatCommandArgs), CharacterStatus.Normal)]
public class LookChatCommandPlugIn : ChatCommandPlugInBase<LookChatCommandArgs>
{
    private const string Command = "/look";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, LookChatCommandArgs arguments)
    {
        Player? otherPlayer;
        if (string.IsNullOrWhiteSpace(arguments.CharacterName))
        {
            otherPlayer = player.CurrentMap?
                .GetAttackablesInRange(player.Position, player.InfoRange)
                .OfType<Player>()
                .Where(other => other != player && other.Inventory is not null)
                .MinBy(other => other.GetDistanceTo(player.Position));
            if (otherPlayer is null)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LookNobodyIsNear)).ConfigureAwait(false);
                return;
            }
        }
        else
        {
            otherPlayer = await this.GetPlayerByCharacterNameAsync(player, arguments.CharacterName).ConfigureAwait(false);
        }

        if (otherPlayer?.Inventory is not { } inventory)
        {
            return;
        }

        await player.ShowCharacterStatsAsync(otherPlayer).ConfigureAwait(false);
        if (!inventory.EquippedItems.Any())
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LookNothingIsEquippedFormat), otherPlayer.Name).ConfigureAwait(false);
            return;
        }

        await player.InvokeViewPlugInAsync<IShowPlayerEquipmentPlugIn>(p => p.ShowPlayerEquipmentAsync(otherPlayer)).ConfigureAwait(false);
    }
}
