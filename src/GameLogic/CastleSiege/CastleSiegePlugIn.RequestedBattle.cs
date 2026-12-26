// <copyright file="CastleSiegePlugIn.RequestedBattle.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.CastleSiege;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.PlugIns;

/// <content>
/// The battles which are held on request, independently of the weekly schedule.
/// </content>
public partial class CastleSiegePlugIn
{
    /// <summary>
    /// How long the result of a requested battle is shown, until the weekly cycle goes on.
    /// </summary>
    private static readonly TimeSpan RequestedBattleResultDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Starts the preparation of a battle between two alliances right away. Neither a registration nor
    /// signs of lord are required, and the ones of the weekly cycle are kept.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="battle">The battle.</param>
    /// <returns>The result.</returns>
    internal async ValueTask<CastleSiegeBattleStartResult> StartBattleAsync(IGameContext gameContext, CastleSiegeRequestedBattle battle)
    {
        if (this.GetContext(gameContext) is not { Configuration.Enabled: true } context
            || gameContext is not IGameServerContext gameServerContext)
        {
            return CastleSiegeBattleStartResult.NotAvailable;
        }

        var logger = gameContext.LoggerFactory.CreateLogger(this.GetType().Name);
        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeBattleStartResult.NotAvailable;
            }

            // Without attackers, the weekly battle can't be decided, so there is nothing to disturb.
            if (context.RequestedBattle is not null
                || (context.CurrentState is CastleSiegeState.Ready or CastleSiegeState.Start or CastleSiegeState.End
                    && context.FinalGuildList.Values.Any(guild => guild.Side is not (CastleSiegeJoinSide.None or CastleSiegeJoinSide.Defense))))
            {
                return CastleSiegeBattleStartResult.BattleIsOngoing;
            }

            // Everything comes back from the database after the battle.
            await context.SaveOwnerAsync().ConfigureAwait(false);
            await context.SaveNpcStatesAsync().ConfigureAwait(false);
            context.KeepStateBeforeBattle(battle);
            context.RequestedBattle = battle;
            try
            {
                if (!await CastleSiegeGuildSelector.SelectGuildsAsync(context, gameServerContext, battle).ConfigureAwait(false))
                {
                    await this.ReturnToScheduleAsync(context, logger).ConfigureAwait(false);
                    return CastleSiegeBattleStartResult.NoOpponents;
                }

                await context.NpcController.RebuildStructuresAsync(battle.StructureHealthPercent).ConfigureAwait(false);
                await HandOverCastleAsync(context, battle).ConfigureAwait(false);
                var utcNow = this._timeProvider.GetUtcNow().UtcDateTime;
                await this.ChangeStateAsync(context, new(CastleSiegeState.Ready, utcNow, utcNow + battle.Preparation), logger).ConfigureAwait(false);
            }
            catch
            {
                await this.ReturnToScheduleAsync(context, logger).ConfigureAwait(false);
                throw;
            }

            return CastleSiegeBattleStartResult.Success;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Cancels a requested battle, so that nobody wins it, and the castle goes back to its former owner.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="battle">The battle.</param>
    /// <returns><c>true</c>, if the battle was still going on.</returns>
    internal async ValueTask<bool> CancelBattleAsync(IGameContext gameContext, CastleSiegeRequestedBattle battle)
    {
        if (this.GetContext(gameContext) is not { } context)
        {
            return false;
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(context.RequestedBattle, battle))
            {
                return false;
            }

            await this.ReturnToScheduleAsync(context, gameContext.LoggerFactory.CreateLogger(this.GetType().Name)).ConfigureAwait(false);
            return true;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Makes the defenders the owner of the castle.
    /// </summary>
    private static async ValueTask HandOverCastleAsync(CastleSiegeContext context, CastleSiegeRequestedBattle battle)
    {
        var defender = context.FinalGuildList.Values.First(guild => guild.Side == CastleSiegeJoinSide.Defense && guild.IsAllianceMaster);
        battle.InitialOwnerGuildId = defender.PersistentGuildId;
        if (CastleSiegeCrownMechanics.ApplyOwner(context, defender.PersistentGuildId))
        {
            await CastleSiegeEconomyNotifier.BroadcastTaxRatesAsync(context).ConfigureAwait(false);
        }

        context.InitializeBattleOwner();
    }

    /// <summary>
    /// Ends the battle on the castle siege map: the structures disappear, and nobody has a side anymore.
    /// </summary>
    private static async ValueTask ClearBattleAsync(CastleSiegeContext context)
    {
        await context.SetPlayerJoinSideAsync().ConfigureAwait(false);
        context.ClearPlayerJoinSides();
        context.ParticipantTracking.Clear();
        await context.NpcController.DespawnAllAsync().ConfigureAwait(false);
        context.MiddleOwnerGuildId = null;
        context.CrownUser = null;
        context.PreviousCrownUser = null;
        Array.Clear(context.SwitchUsers);
        context.CrownAccumulatedTime = TimeSpan.Zero;
        context.IsCrownAvailable = false;
        context.LastCrownUpdateUtc = DateTime.MinValue;
        context.LastBroadcastSwitchInfos.Clear();
        context.LastBroadcastCrownAvailability = null;
        context.NextParticipantUpdateUtc = DateTime.MaxValue;
        context.NextMiniMapUpdateUtc = DateTime.MaxValue;
    }

    private async ValueTask AdvanceRequestedBattleAsync(CastleSiegeContext context, CastleSiegeRequestedBattle battle, DateTime utcNow, ILogger logger)
    {
        switch (context.CurrentState)
        {
            case CastleSiegeState.Ready:
                await this.ChangeStateAsync(context, new(CastleSiegeState.Start, utcNow, utcNow + battle.Duration), logger).ConfigureAwait(false);
                break;
            case CastleSiegeState.Start:
                battle.IsCaptured = context.MiddleOwnerGuildId != battle.InitialOwnerGuildId;
                context.RestoreEconomyOfReturningOwner(battle);
                await this.ChangeStateAsync(context, new(CastleSiegeState.End, utcNow, utcNow + RequestedBattleResultDuration), logger).ConfigureAwait(false);
                break;
            default:
                await this.ReturnToScheduleAsync(context, logger).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Forgets the requested battle and continues the weekly cycle like after a start of the server.
    /// </summary>
    private async ValueTask ReturnToScheduleAsync(CastleSiegeContext context, ILogger logger)
    {
        var previousState = context.CurrentState;
        await this.DiscardRequestedBattleAsync(context).ConfigureAwait(false);

        var utcNow = this._timeProvider.GetUtcNow().UtcDateTime;
        context.SetPeriod(context.Schedule.GetCurrentEventPeriod(utcNow));
        await CleanUpMissedCycleEndAsync(context, logger).ConfigureAwait(false);
        if (context.CurrentState == CastleSiegeState.End)
        {
            // The beginning of this state passed during the requested battle.
            await ResetLordsMixCountAsync(context).ConfigureAwait(false);
        }

        this.ConfigureNotifications(context, utcNow);
        await this.OnEnterStateAsync(context, true, false).ConfigureAwait(false);
        await this.BroadcastStateUpdateAsync(context).ConfigureAwait(false);
        logger.LogInformation(
            "The requested Castle Siege battle is over. The weekly cycle goes on in state {state}, which ends at {stateEndUtc}.",
            context.CurrentState,
            context.StateEndTimeUtc);
        await context.GameContext.PlugInManager.NotifyPlugInsAsync<ICastleSiegeStateChangedPlugIn>(
            p => p.CastleSiegeStateChangedAsync(context.GameContext, context, previousState),
            logger).ConfigureAwait(false);
    }

    private async ValueTask DiscardRequestedBattleAsync(CastleSiegeContext context)
    {
        if (context.RequestedBattle is not { } battle)
        {
            return;
        }

        await context.KillAllLifeStonesAsync().ConfigureAwait(false);
        context.FinalGuildList.Clear();
        await ClearBattleAsync(context).ConfigureAwait(false);
        context.NpcController.ForgetStructures();
        context.RestoreStateBeforeBattle(battle);
        await context.LoadAsync().ConfigureAwait(false);
        context.RequestedBattle = null;
        await CastleSiegeEconomyNotifier.BroadcastTaxRatesAsync(context).ConfigureAwait(false);
    }
}
