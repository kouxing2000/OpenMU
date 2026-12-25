// <copyright file="PvpSwitchPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Switches the fights between players (and bots) in the open world on or off, at any time by the chat
/// command '/pvp'. While it's on, the usual rules of the game apply.
/// </summary>
/// <remarks>
/// Fights to which both sides agreed stay possible: guild wars including battle soccer, duels, mini
/// games with player killing, and the castle siege. Monsters are never affected.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.PvpSwitchPlugIn_Name), Description = nameof(PlugInResources.PvpSwitchPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E64B0D27-8C1F-4A95-B3D8-27F5A09C61BE")]
public class PvpSwitchPlugIn
    : IFeaturePlugIn,
    IPlayerAttackRestrictionPlugIn,
    ISupportCustomConfiguration<PvpSwitchConfiguration>,
    ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public PvpSwitchConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets a value indicating whether players and bots can damage each other in the open world.
    /// </summary>
    public bool IsPvpEnabled => this.Configuration?.IsPvpEnabled ?? true;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PvpSwitchConfiguration();

    /// <inheritdoc />
    public void CheckAttack(Player attacker, Player defender, CancelEventArgs eventArgs)
    {
        if (!this.IsPvpEnabled && !IsAgreedFight(attacker, defender))
        {
            eventArgs.Cancel = true;
        }
    }

    /// <summary>
    /// Determines whether the attacker may damage the defender, as far as it's up to the switch.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="defender">The defender.</param>
    /// <returns><c>true</c>, if the fight is allowed; otherwise, <c>false</c>.</returns>
    internal static bool IsFightAllowed(Player attacker, Player defender)
        => attacker.GameContext.FeaturePlugIns.GetPlugIn<PvpSwitchPlugIn>() is not { IsPvpEnabled: false }
           || IsAgreedFight(attacker, defender);

    /// <summary>
    /// Switches the fights on or off, and stores it for the next start of the server.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="isEnabled">Whether players and bots can damage each other in the open world.</param>
    /// <param name="logger">The logger.</param>
    internal async ValueTask SwitchAsync(IGameContext gameContext, bool isEnabled, ILogger logger)
    {
        var configuration = this.Configuration ??= new PvpSwitchConfiguration();
        configuration.IsPvpEnabled = isEnabled;
        await PlugInConfigurationPersistence.TryPersistAsync(gameContext, typeof(PvpSwitchPlugIn), configuration, logger).ConfigureAwait(false);
    }

    private static bool IsAgreedFight(Player attacker, Player defender)
        => attacker.IsGuildWarOpponent(defender)
           || attacker.IsDuelOpponent(defender)
           || (attacker.CurrentMiniGame is { AllowPlayerKilling: true } miniGame && ReferenceEquals(miniGame, defender.CurrentMiniGame))
           || IsCastleSiegeFight(attacker, defender);

    private static bool IsCastleSiegeFight(Player attacker, Player defender)
        => attacker.CurrentMap is { } map
           && ReferenceEquals(map, defender.CurrentMap)
           && attacker.GameContext.Configuration.CastleSiegeConfiguration?.CastleSiegeMapDefinition?.Number == map.Definition.Number
           && CastleSiegeContextResolver.GetContext(attacker)?.IsEventRunning == true;
}
