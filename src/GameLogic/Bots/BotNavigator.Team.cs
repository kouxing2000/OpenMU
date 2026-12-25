// <copyright file="BotNavigator.Team.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.GameLogic.Offline;

/// <content>
/// The behavior of a bot in the team of a player, see <see cref="BotTeamHandler"/>.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// The least distance to the leader at which a member of the team arrives.
    /// </summary>
    private const int MinimumTeamDistance = 2;

    /// <summary>
    /// The highest distance to the leader at which a member of the team arrives.
    /// </summary>
    private const int MaximumTeamDistance = 6;

    /// <summary>
    /// How long the leader has to be on a map before the team follows. It's just enough for the client of the
    /// player to load the map, and to not get dragged through a map which the player only passes.
    /// </summary>
    private static readonly TimeSpan TeamSettleTime = TimeSpan.FromSeconds(3);

    private GameMap? _teamMap;
    private DateTimeOffset _teamMapSinceUtc;

    /// <summary>
    /// Keeps a member of the team of a player around its leader. In contrast to a bot which was just invited
    /// into a party, it follows everywhere at once, without paying for it, no matter if the map is too strong
    /// for it, and it does no errands.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="inSafezone">Whether the bot stands in the safezone.</param>
    /// <param name="isStuck">Whether the bot didn't move for a while.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot belongs to a team, so that its own routine has to wait.</returns>
    internal async ValueTask<bool> TryFollowTeamLeaderAsync(GameMap map, bool inSafezone, bool isStuck, CancellationToken cancellationToken)
    {
        if (!this._player.IsTeamMember)
        {
            this._teamMap = null;
            return false;
        }

        if (this._player.Party is not { } party
            || !party.PartyList.Any(member => member is OfflinePartyMember || (member is Player and not OfflinePlayer)))
        {
            // The player left the party, or sent the bot away.
            this._player.IsTeamMember = false;
            return false;
        }

        if (party.PartyMaster is not Player leader || leader is OfflinePlayer)
        {
            // The player lost the connection. The bot keeps the place in the party for a while (see
            // BotPartyHandler), and follows its own routine until then.
            return false;
        }

        this.AbandonErrandsOfTeamMember();
        if (!leader.IsAlive
            || leader.CurrentMap is not { } leaderMap
            || !BotGatheringHandler.IsPlaceAllowed(leader))
        {
            // The bot waits until the leader respawned or left the event. It enters an event together with
            // the leader, see BotMiniGameHandler.
            this._teamMap = null;
            return true;
        }

        var now = this._timeProvider.GetUtcNow();
        if (!ReferenceEquals(this._teamMap, leaderMap))
        {
            this._teamMap = leaderMap;
            this._teamMapSinceUtc = now;
        }

        if (IsOutOfReach(map, this._player.Position, leaderMap, leader.Position))
        {
            if (now - this._teamMapSinceUtc >= TeamSettleTime)
            {
                await this.ArriveAsync(leaderMap, leader, MinimumTeamDistance, MaximumTeamDistance, leader.Position).ConfigureAwait(false);
            }

            return true;
        }

        if (this._player.IsWalking && !isStuck)
        {
            return true;
        }

        if (isStuck)
        {
            this._lastMoveUtc = DateTime.UtcNow;
        }

        await this.EvaluateFollowerHuntingAsync(map, leader, inSafezone, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Brings a member of the team out of an event when its leader left it, e.g. by dying there. Otherwise
    /// the leader would have to wait until the bots finished the event.
    /// </summary>
    /// <returns><c>true</c>, if the leader is outside, so that the bot has no business in the event anymore.</returns>
    internal async ValueTask<bool> TryLeaveEventWithTeamLeaderAsync()
    {
        if (!this._player.IsTeamMember
            || this._player.Party?.PartyMaster is not Player leader
            || leader is OfflinePlayer
            || !leader.IsAlive
            || leader.CurrentMap is not { } leaderMap
            || !BotGatheringHandler.IsPlaceAllowed(leader))
        {
            this._teamMap = null;
            return false;
        }

        var now = this._timeProvider.GetUtcNow();
        if (!ReferenceEquals(this._teamMap, leaderMap))
        {
            this._teamMap = leaderMap;
            this._teamMapSinceUtc = now;
        }

        if (now - this._teamMapSinceUtc < TeamSettleTime)
        {
            return false;
        }

        await this.ArriveAsync(leaderMap, leader, MinimumTeamDistance, MaximumTeamDistance, leader.Position).ConfigureAwait(false);
        return true;
    }

    private void AbandonErrandsOfTeamMember()
    {
        this._player.HuntingSpot = null;
        if (this._player.IsOnShoppingTrip || this._player.IsOnBuffTrip || this._player.IsOnChaosMachineTrip || this._player.HasRevengeIntent)
        {
            this.AbandonErrands();
        }
    }
}
