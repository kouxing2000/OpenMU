// <copyright file="SiegeChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which starts a castle siege between the alliance of the player and an alliance of bots.
/// </summary>
[Guid("4F0B7C62-9D3E-4A51-B8C7-62E1A5D09F34")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SiegeChatCommandPlugIn_Name), Description = nameof(PlugInResources.SiegeChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(SiegeChatCommandArgs), CharacterStatus.Normal)]
public class SiegeChatCommandPlugIn : ChatCommandPlugInBase<SiegeChatCommandArgs>
{
    private const string Command = "/siege";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, SiegeChatCommandArgs arguments)
    {
        if (BotFeaturePlugIn.GetSiegeHandler(player.GameContext) is not { } handler
            || BotFeaturePlugIn.GetConfiguration(player.GameContext) is not { } configuration)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.BotsNoneToGather)).ConfigureAwait(false);
            return;
        }

        switch (arguments.Action?.ToLowerInvariant())
        {
            case null or "" or "attack":
                await StartAsync(player, handler, configuration, true).ConfigureAwait(false);
                break;
            case "defend":
                await StartAsync(player, handler, configuration, false).ConfigureAwait(false);
                break;
            case "status":
                await ShowStatusAsync(player, handler.Siege).ConfigureAwait(false);
                break;
            case "stop" or "off":
                await StopAsync(player, handler).ConfigureAwait(false);
                break;
            default:
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SiegeUsage)).ConfigureAwait(false);
                break;
        }
    }

    private static async ValueTask StartAsync(Player player, BotSiegeHandler handler, BotConfiguration configuration, bool playerAttacks)
    {
        var result = await handler.StartAsync(player, playerAttacks, configuration, DateTime.UtcNow).ConfigureAwait(false);
        if (result == BotSiegeStartResult.NotGuildMaster && await LeaderChatCommandPlugIn.TakeOverAsync(player).ConfigureAwait(false))
        {
            result = await handler.StartAsync(player, playerAttacks, configuration, DateTime.UtcNow).ConfigureAwait(false);
        }

        var message = result switch
        {
            BotSiegeStartResult.NotAvailable => nameof(PlayerMessage.SiegeNotAvailable),
            BotSiegeStartResult.BattleIsOngoing => nameof(PlayerMessage.SiegeIsOngoing),
            BotSiegeStartResult.NotGuildMaster => nameof(PlayerMessage.SiegeNotGuildMaster),
            BotSiegeStartResult.PlayerIsBusy => nameof(PlayerMessage.SiegePlayerIsBusy),
            BotSiegeStartResult.NoOpponents => nameof(PlayerMessage.SiegeNoOpponents),
            _ => null,
        };
        if (message is not null)
        {
            await player.ShowLocalizedBlueMessageAsync(message).ConfigureAwait(false);
        }
    }

    private static async ValueTask StopAsync(Player player, BotSiegeHandler handler)
    {
        if (handler.Siege is { } siege
            && siege.HostName != player.Name
            && player.SelectedCharacter?.CharacterStatus < CharacterStatus.GameMaster)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SiegeOnlyStarterStopsFormat), siege.HostName).ConfigureAwait(false);
            return;
        }

        if (!await handler.StopAsync().ConfigureAwait(false))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SiegeNone)).ConfigureAwait(false);
        }
    }

    private static async ValueTask ShowStatusAsync(Player player, BotSiege? siege)
    {
        if (siege is not { IsActive: true })
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SiegeNone)).ConfigureAwait(false);
            return;
        }

        var context = siege.Context;
        var attackers = siege.Orders.Count(order => order.IsAttacker);
        await player.ShowLocalizedBlueMessageAsync(
            siege.IsFighting ? nameof(PlayerMessage.SiegeStatusFightingFormat) : nameof(PlayerMessage.SiegeStatusPreparingFormat),
            context.GetRemainingTime(DateTime.UtcNow).ToString(@"mm\:ss"),
            attackers,
            siege.Orders.Count - attackers).ConfigureAwait(false);

        var gates = siege.GetStandingGates();
        for (var i = 0; i < siege.Field.GateLines.Count; i++)
        {
            var line = siege.Field.GateLines[i];
            var state = line.All(gates.ContainsKey)
                ? string.Join(", ", line.Select(position => gates[position]).Select(gate => $"{gate.Health * 100L / Math.Max(1, gate.MaximumHealth)}%"))
                : player.GetLocalizedMessage(nameof(PlayerMessage.SiegeStatusLineBroken));
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SiegeStatusLineFormat), i + 1, state).ConfigureAwait(false);
        }

        await player.ShowLocalizedBlueMessageAsync(
            nameof(PlayerMessage.SiegeStatusHallFormat),
            GetHolder(player, siege, 0),
            GetHolder(player, siege, 1),
            (int)context.CrownAccumulatedTime.TotalSeconds,
            context.Configuration.CrownHoldTimeSeconds).ConfigureAwait(false);
    }

    private static string GetHolder(Player player, BotSiege siege, int switchIndex)
    {
        var message = siege.Context.SwitchUsers[switchIndex] is not { } user
            ? nameof(PlayerMessage.SiegeSwitchOfNobody)
            : siege.Context.GetPlayerJoinSide(user) == CastleSiegeJoinSide.Defense
                ? nameof(PlayerMessage.SiegeSwitchOfDefenders)
                : nameof(PlayerMessage.SiegeSwitchOfAttackers);
        return player.GetLocalizedMessage(message);
    }
}
