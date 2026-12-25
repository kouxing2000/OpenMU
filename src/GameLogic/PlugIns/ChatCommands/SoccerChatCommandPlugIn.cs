// <copyright file="SoccerChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which starts a soccer match between the team of the player and a team of bots.
/// </summary>
[Guid("A92D5E3B-6C07-4B18-8F4E-0D73C1B9E526")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SoccerChatCommandPlugIn_Name), Description = nameof(PlugInResources.SoccerChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(SoccerChatCommandArgs), CharacterStatus.Normal)]
public class SoccerChatCommandPlugIn : ChatCommandPlugInBase<SoccerChatCommandArgs>
{
    private const string Command = "/soccer";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, SoccerChatCommandArgs arguments)
    {
        if (BotFeaturePlugIn.GetSoccerHandler(player.GameContext) is not { } handler)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsNoneToGather)).ConfigureAwait(false);
            return;
        }

        if (string.Equals(arguments.Players, "off", StringComparison.OrdinalIgnoreCase))
        {
            if (!await handler.StopAsync().ConfigureAwait(false))
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SoccerNoMatch)).ConfigureAwait(false);
            }

            return;
        }

        var teamSize = BotSoccerHandler.DefaultTeamSize;
        if (!string.IsNullOrWhiteSpace(arguments.Players)
            && (!int.TryParse(arguments.Players, NumberStyles.None, CultureInfo.InvariantCulture, out teamSize)
                || teamSize is < 1 or > BotSoccerHandler.MaximumTeamSize))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SoccerUsageFormat), BotSoccerHandler.MaximumTeamSize).ConfigureAwait(false);
            return;
        }

        var message = await handler.StartAsync(player, teamSize, DateTime.UtcNow).ConfigureAwait(false) switch
        {
            BotSoccerStartResult.NoField => nameof(PlayerMessage.SoccerNoField),
            BotSoccerStartResult.FieldIsTaken => nameof(PlayerMessage.SoccerFieldIsTaken),
            BotSoccerStartResult.PlayerIsBusy => nameof(PlayerMessage.SoccerPlayerIsBusy),
            BotSoccerStartResult.NoOpponents => nameof(PlayerMessage.SoccerNoOpponents),
            _ => null,
        };
        if (message is not null)
        {
            await player.ShowLocalizedBlueMessageAsync(message).ConfigureAwait(false);
        }
    }
}
