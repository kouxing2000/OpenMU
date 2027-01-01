// <copyright file="BotNavigator.Revenge.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The way of a bot back to the player who killed it, see <see cref="BotRevengePlugIn"/>.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// How far away the bot notices its killer. A player sees about as far.
    /// </summary>
    private const int RevengeSightRange = 15;

    /// <summary>
    /// At how many places around the place of its death the bot looks for its killer, before it gives up.
    /// </summary>
    private const int RevengeSearchPlaces = 4;

    /// <summary>
    /// The highest distance of these places to the place of the death.
    /// </summary>
    private const int RevengeSearchRange = 20;

    private BotRevenge? _revenge;
    private Point? _revengeSearchPlace;
    private int _revengeSearches;

    /// <summary>
    /// Gets the place to which the bot goes, if there is one.
    /// </summary>
    internal Point? Destination => this._hasDestination ? this._destination : null;

    /// <summary>
    /// Brings the bot back to the place of its death, by the same warps as a player when it can't walk there, and lets it
    /// look for its killer there. When it meets the killer, it attacks, as soon as there is room in the fight
    /// (see <see cref="BotFight"/>) and the rules of the game allow it (see <see cref="BotPvpRules"/>).
    /// Monsters along the route do not stop the march (self-defense still engages ones right
    /// next to the bot); a bot that stopped to farm would never arrive within the revenge time.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="inSafezone">Indicates whether the bot currently is in the safezone of the map.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns>True, if the revenge consumed this tick.</returns>
    internal async ValueTask<bool> TryRevengeAsync(GameMap map, bool inSafezone, CancellationToken cancellationToken)
    {
        if (this._player.GetRunningRevenge() is not { } revenge)
        {
            this._revenge = null;
            return false;
        }

        if (!ReferenceEquals(this._revenge, revenge))
        {
            this._revenge = revenge;
            this._revengeSearchPlace = null;
            this._revengeSearches = 0;
        }

        if (!object.Equals(map.Definition, revenge.DeathMap))
        {
            return await this.TryWarpForRevengeAsync(revenge, cancellationToken).ConfigureAwait(false);
        }

        if (ReferenceEquals(revenge.Killer.CurrentMap, map)
            && !revenge.Killer.IsAtSafezone()
            && this._player.GetDistanceTo(revenge.Killer.Position) <= RevengeSightRange
            && await this.TryFaceKillerAsync(map, revenge.Killer, inSafezone, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        if (this._player.GetRunningRevenge() is null)
        {
            return false;
        }

        var place = this._revengeSearchPlace ?? revenge.DeathPosition;
        if (this._player.GetDistanceTo(place) <= HuntingRange)
        {
            if (this._revengeSearches >= RevengeSearchPlaces
                || BotStandingPlace.TryFind(map, revenge.DeathPosition, HuntingRange, RevengeSearchRange, mayBeInSafezone: false) is not { } nextPlace)
            {
                this._player.ExpireRevenge("the killer is gone");
                return false;
            }

            this._revengeSearches++;
            this._revengeSearchPlace = place = nextPlace;
        }

        if (await this.TravelTowardAsync(map, place, cancellationToken).ConfigureAwait(false))
        {
            this._destination = place;
            this._hasDestination = true;
            return true;
        }

        if (this._revengeSearches > 0)
        {
            // It is where it died, just this one place can't be reached.
            this._revengeSearchPlace = revenge.DeathPosition;
            return true;
        }

        return await this.TryWarpForRevengeAsync(revenge, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Goes for the killer in sight.
    /// </summary>
    /// <returns><c>true</c>, if the bot fights, waits or walks; <c>false</c>, if it can't get to the killer.</returns>
    private async ValueTask<bool> TryFaceKillerAsync(GameMap map, Player killer, bool inSafezone, CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow - this._player.LastAttackUtc < StuckTimeout)
        {
            // It stands still because it fights.
            this._lastMoveUtc = DateTime.UtcNow;
        }

        if (!inSafezone)
        {
            if (!BotFight.HasRoomFor(this._player, killer, DateTime.UtcNow))
            {
                // Somebody else fights the killer right now. This bot is the next one.
                this._lastMoveUtc = DateTime.UtcNow;
                this._hasDestination = false;
                return true;
            }

            this._player.RegisterAggressor(killer);
            if (!BotPvpRules.IsLegalPvpTarget(this._player, killer))
            {
                this._player.ForgetAggressor();
                this._player.ExpireRevenge("the bot must not attack its killer");
                return false;
            }

            if (this._player.GetDistanceTo(killer.Position) <= TravelStopRange)
            {
                // The combat handler does the rest.
                this._hasDestination = false;
                return true;
            }
        }

        if (!await this.TravelTowardAsync(map, killer.Position, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        this._destination = killer.Position;
        this._hasDestination = true;
        return true;
    }

    /// <summary>
    /// Warps to the map or the floor of the death. That's how a bot gets there when it came back to life somewhere else,
    /// e.g. on the first floor of the Lost Tower.
    /// </summary>
    private async ValueTask<bool> TryWarpForRevengeAsync(BotRevenge revenge, CancellationToken cancellationToken)
    {
        if (this._timeProvider.GetUtcNow() - this._lastWarpUtc < FollowWarpCooldown
            || revenge.Killer.CurrentMap is not { } deathMap)
        {
            // It warped a moment ago, or the killer is changing the floor right now.
            return true;
        }

        if (this.FindBestReachableLegalWarp(deathMap, revenge.DeathPosition, cancellationToken) is not { } warp)
        {
            this._player.ExpireRevenge("no way back to the place of the death");
            return false;
        }

        this._lastWarpUtc = this._timeProvider.GetUtcNow();
        this._hasDestination = false;
        this._travelPath = null;
        this._player.Logger.LogInformation("Bot '{Name}' warps to {Warp} to avenge its death.", this._player.Name, warp.Name);

        // Paid like a player's warp, which also checks every requirement the game checks.
        await WarpAction.WarpToAsync(this._player, warp).ConfigureAwait(false);
        await this.TryPersistCurrentMapAsync(this._player.CurrentMap?.Definition ?? deathMap.Definition).ConfigureAwait(false);
        return true;
    }
}
