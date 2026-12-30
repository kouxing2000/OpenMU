// <copyright file="TeamChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which fills the party of the player with bots which follow the player everywhere.
/// </summary>
[Guid("5E0C7F64-8B1D-4A92-B3E7-2F96D4A81C05")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TeamChatCommandPlugIn_Name), Description = nameof(PlugInResources.TeamChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TeamChatCommandArgs), CharacterStatus.Normal)]
public class TeamChatCommandPlugIn : ChatCommandPlugInBase<TeamChatCommandArgs>
{
    private const string Command = "/team";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, TeamChatCommandArgs arguments)
    {
        if (string.Equals(arguments.Bots, "status", StringComparison.OrdinalIgnoreCase))
        {
            await ShowStatusAsync(player).ConfigureAwait(false);
            return;
        }

        RegularTeamAtLoginPlugIn.Cancel(player);
        if (string.Equals(arguments.Bots, "off", StringComparison.OrdinalIgnoreCase))
        {
            var message = await BotTeamHandler.DismissAsync(player).ConfigureAwait(false)
                ? nameof(PlayerMessage.TeamDismissed)
                : nameof(PlayerMessage.TeamNone);
            await player.ShowLocalizedBlueMessageAsync(message).ConfigureAwait(false);
            return;
        }

        var maximum = player.GameContext.Configuration.MaximumPartySize - 1;
        int? count = null;
        if (!string.IsNullOrWhiteSpace(arguments.Bots))
        {
            if (!int.TryParse(arguments.Bots, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number < 1
                || number > maximum)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamUsageFormat), maximum).ConfigureAwait(false);
                return;
            }

            count = number;
        }

        var result = await BotTeamHandler.FormAsync(player, count).ConfigureAwait(false);
        switch (result.Status)
        {
            case BotTeamStatus.PlayerIsBusy:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamPlayerIsBusy)).ConfigureAwait(false);
                break;
            case BotTeamStatus.PlayerIsNotPartyMaster:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamNotPartyMaster)).ConfigureAwait(false);
                break;
            case BotTeamStatus.PartyIsFull:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamPartyIsFull)).ConfigureAwait(false);
                break;
            case BotTeamStatus.NobodyIsFree:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamNobodyIsFree)).ConfigureAwait(false);
                break;
            default:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamFormedFormat), string.Join(", ", result.Members.Select(member => $"{member.Name} {member.Level}"))).ConfigureAwait(false);
                if (result.NewRegulars.Count > 0)
                {
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamRegularsFormat), string.Join(", ", result.NewRegulars.Select(member => member.Name))).ConfigureAwait(false);
                    var howTo = player.GameContext.PlugInManager.IsPlugInActive(typeof(RegularTeamAtLoginPlugIn))
                        ? nameof(PlayerMessage.TeamRegularsAtLogin)
                        : nameof(PlayerMessage.TeamRegularsHowTo);
                    await player.ShowLocalizedBlueMessageAsync(howTo).ConfigureAwait(false);
                }

                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamHowTo)).ConfigureAwait(false);
                break;
        }
    }

    private static async ValueTask ShowStatusAsync(Player player)
    {
        var members = player.Party?.PartyList.OfType<Player>().Where(member => member != player).ToList() ?? [];
        if (members.Count == 0)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamNone)).ConfigureAwait(false);
            return;
        }

        foreach (var member in members)
        {
            await player.ShowCharacterStatsAsync(member).ConfigureAwait(false);
        }
    }
}
