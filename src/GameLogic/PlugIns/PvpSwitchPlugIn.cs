// <copyright file="PvpSwitchPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.GuildWar;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Switches the fights between players (and bots) in the open world on or off, at any time by the chat
/// command '/pvp'. While it's on, the usual rules of the game apply. Players of the same side can be
/// protected from each other all the time, see <see cref="PvpSwitchConfiguration.ProtectsAllies"/>.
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
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<PvpSwitchConfiguration>,
    ISupportDefaultCustomConfiguration
{
    /// <summary>
    /// How often the alliances are looked up. The guild server can't be asked during a hit.
    /// </summary>
    private static readonly TimeSpan AllianceUpdateInterval = TimeSpan.FromSeconds(5);

    private readonly ConditionalWeakTable<IGameContext, KnownAlliances> _alliances = new();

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
        if (this.IsPrevented(attacker, defender))
        {
            eventArgs.Cancel = true;
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (this.Configuration is not { ProtectsAllies: true })
        {
            return;
        }

        var known = this._alliances.GetValue(gameContext, _ => new KnownAlliances());
        var now = DateTime.UtcNow;
        if (now >= known.NextUpdateUtc)
        {
            known.NextUpdateUtc = now + AllianceUpdateInterval;
            await this.UpdateAlliancesAsync(gameContext).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // The alliances are looked up regularly anyway.
    }

    /// <summary>
    /// Determines whether the attacker may damage the defender, as far as it's up to the switch.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="defender">The defender.</param>
    /// <returns><c>true</c>, if the fight is allowed; otherwise, <c>false</c>.</returns>
    internal static bool IsFightAllowed(Player attacker, Player defender)
        => attacker.GameContext.FeaturePlugIns.GetPlugIn<PvpSwitchPlugIn>()?.IsPrevented(attacker, defender) is not true;

    /// <summary>
    /// Looks up the alliances of all guilds whose members are in the game.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    internal async ValueTask UpdateAlliancesAsync(IGameContext gameContext)
    {
        if (gameContext is not IGameServerContext { GuildServer: { } guildServer })
        {
            return;
        }

        var allianceByGuild = new Dictionary<uint, uint>();
        foreach (var guildId in (await gameContext.GetPlayersAsync().ConfigureAwait(false)).Select(player => player.GuildStatus?.GuildId).OfType<uint>().Distinct())
        {
            if (allianceByGuild.ContainsKey(guildId))
            {
                continue;
            }

            var guilds = await guildServer.GetAllianceGuildsAsync(guildId).ConfigureAwait(false);
            foreach (var guild in guilds)
            {
                // Any identifier which is the same for all of its guilds is good enough for the alliance.
                allianceByGuild[guild.Id] = guilds.Min(member => member.Id);
            }
        }

        this._alliances.GetValue(gameContext, _ => new KnownAlliances()).AllianceByGuild = allianceByGuild;
    }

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
        => attacker.IsGuildWarEnemy(defender)
           || attacker.IsDuelOpponent(defender)
           || (attacker.CurrentMiniGame is { AllowPlayerKilling: true } miniGame && ReferenceEquals(miniGame, defender.CurrentMiniGame) && !miniGame.AreAllies(attacker, defender))
           || IsCastleSiegeFight(attacker, defender);

    private static bool IsCastleSiegeFight(Player attacker, Player defender)
        => attacker.CurrentMap is { } map
           && ReferenceEquals(map, defender.CurrentMap)
           && attacker.GameContext.Configuration.CastleSiegeConfiguration?.CastleSiegeMapDefinition?.Number == map.Definition.Number
           && CastleSiegeContextResolver.GetContext(attacker)?.IsEventRunning == true;

    private bool IsPrevented(Player attacker, Player defender)
        => (!this.IsPvpEnabled || (this.Configuration is { ProtectsAllies: true } && this.AreAllies(attacker, defender)))
           && !IsAgreedFight(attacker, defender);

    private bool AreAllies(Player attacker, Player defender)
    {
        if (attacker.Party is { } party && ReferenceEquals(party, defender.Party))
        {
            return true;
        }

        if (attacker.GuildStatus is not { } attackerGuild || defender.GuildStatus is not { } defenderGuild)
        {
            return false;
        }

        return attackerGuild.GuildId == defenderGuild.GuildId
               || (this._alliances.TryGetValue(attacker.GameContext, out var known)
                   && known.AllianceByGuild.TryGetValue(attackerGuild.GuildId, out var attackerAlliance)
                   && known.AllianceByGuild.TryGetValue(defenderGuild.GuildId, out var defenderAlliance)
                   && attackerAlliance == defenderAlliance);
    }

    /// <summary>
    /// The alliances of the guilds whose members are in the game.
    /// </summary>
    private sealed class KnownAlliances
    {
        private IReadOnlyDictionary<uint, uint> _allianceByGuild = new Dictionary<uint, uint>();

        /// <summary>
        /// Gets or sets the identifier of the alliance for each guild which is in one.
        /// </summary>
        public IReadOnlyDictionary<uint, uint> AllianceByGuild
        {
            get => Volatile.Read(ref this._allianceByGuild);
            set => Volatile.Write(ref this._allianceByGuild, value);
        }

        /// <summary>
        /// Gets or sets the time of the next update.
        /// </summary>
        public DateTime NextUpdateUtc { get; set; }
    }
}
