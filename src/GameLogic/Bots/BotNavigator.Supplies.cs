// <copyright file="BotNavigator.Supplies.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The part which lets the bots of the players' teams get new gear: when the player returns to a town, they go
/// shopping, too.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// A companion gets new gear without a visit in town when its level changed by this number.
    /// </summary>
    private const int CompanionOutfitLevels = 10;

    /// <summary>
    /// The members of a team don't all set off at the same moment.
    /// </summary>
    private const int MaximumShoppingDelayMilliseconds = 3000;

    /// <summary>
    /// How long a member of a team walks to the merchant. After that, it gets everything where it stands.
    /// </summary>
    private static readonly TimeSpan TeamShoppingTimeout = TimeSpan.FromSeconds(40);

    private DateTimeOffset? _teamShoppingStartUtc;
    private Point? _teamMerchant;
    private bool _isTeamShoppingDone;
    private BotChoices? _teamShoppingChoices;
    private int _outfitLevel;

    /// <summary>
    /// Lets a member of a team visit a merchant once each time when its leader comes to a town: it walks there,
    /// sells, repairs and buys, and returns to the side of its leader. When there is no merchant, or no way to
    /// one, it gets everything where it stands. It goes again when somebody talks it into other gear meanwhile.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="leader">The player who leads the team.</param>
    /// <param name="isStuck">Whether the bot didn't move for a while.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot is busy with shopping.</returns>
    private async ValueTask<bool> TryShopWithTeamAsync(GameMap map, Player leader, bool isStuck, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(leader.CurrentMap, map)
            || !leader.IsAtSafezone()
            || !this._player.IsAtSafezone()
            || !this._player.IsAlive
            || this._player.SiegeOrder is not null)
        {
            this._teamShoppingStartUtc = null;
            this._teamMerchant = null;
            this._isTeamShoppingDone = false;
            return false;
        }

        var choices = BotChoices.Get(this._player.Name);
        if (this._isTeamShoppingDone && choices != this._teamShoppingChoices)
        {
            this._teamShoppingStartUtc = null;
            this._teamMerchant = null;
            this._isTeamShoppingDone = false;
        }

        var now = this._timeProvider.GetUtcNow();
        this._teamShoppingStartUtc ??= now + TimeSpan.FromMilliseconds(Rand.NextInt(0, MaximumShoppingDelayMilliseconds));
        if (this._isTeamShoppingDone || now < this._teamShoppingStartUtc)
        {
            return false;
        }

        if (this._teamMerchant is null)
        {
            this._teamShoppingChoices = choices;
            if (!BotShoppingHandler.NeedsSupplies(this._player))
            {
                this._isTeamShoppingDone = true;
                return false;
            }

            this._teamMerchant = BotShoppingHandler.FindMerchantForTeam(this._player, map);
        }

        var isAtMerchant = this._teamMerchant is { } merchant && this._player.GetDistanceTo(merchant) <= MerchantTalkRange;
        if (this._teamMerchant is { } target && !isAtMerchant && now - this._teamShoppingStartUtc < TeamShoppingTimeout)
        {
            if (this._player.IsWalking && !isStuck)
            {
                return true;
            }

            if (isStuck)
            {
                this._lastMoveUtc = DateTime.UtcNow;
                this._travelPath = null;
            }

            this._destination = target;
            this._hasDestination = true;
            if (await this.TravelTowardAsync(map, target, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        var visitedMerchant = isAtMerchant ? this._teamMerchant : null;
        this._player.PendingBotActions.Enqueue(() => this.SupplyAsync(map, visitedMerchant));
        this._isTeamShoppingDone = true;
        this._hasDestination = false;
        this._lastMoveUtc = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Outfits a companion when it enters the game, and when its level changed a lot on the way.
    /// </summary>
    private void OutfitCompanion()
    {
        if (this._player.IsTeamMember
            || !BotCompanions.IsCompanion(this._player)
            || (this._outfitLevel != 0 && Math.Abs(this._player.Level - this._outfitLevel) < CompanionOutfitLevels))
        {
            return;
        }

        this._outfitLevel = this._player.Level;
        this._player.PendingBotActions.Enqueue(() => this.SupplyAsync(null, null));
    }

    /// <summary>
    /// The visit of the merchant, as it runs inside the MU Helper tick.
    /// </summary>
    private async ValueTask SupplyAsync(GameMap? map, Point? merchant)
    {
        BotOutfitter.ProvideFunds(this._player);
        if (map is null
            || merchant is not { } position
            || !await BotShoppingHandler.TryTradeAsync(this._player, map, position, 0).ConfigureAwait(false))
        {
            _ = await BotShoppingHandler.RepairGearAsync(this._player).ConfigureAwait(false);
        }

        await BotOutfitter.SupplyAsync(this._player).ConfigureAwait(false);
        await BotJewelHandler.TryUpgradeGearAsync(this._player).ConfigureAwait(false);
    }
}
