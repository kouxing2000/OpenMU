// <copyright file="ItemPickupHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Offline;

using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.MiniGames;
using MUnique.OpenMU.GameLogic.MuHelper;
using MUnique.OpenMU.GameLogic.PlayerActions.Items;

/// <summary>
/// Handles item and zen pickup for the offline player.
/// </summary>
public sealed class ItemPickupHandler
{
    private const byte MinPickupRange = 1;

    /// <summary>
    /// How often the player walks towards the same drop before giving up on it.
    /// </summary>
    private const int MaximumWalksPerDrop = 3;

    /// <summary>
    /// How far away from the drop a player may be, so that the bots still leave it alone. It's as far as the client shows
    /// a drop: who went on doesn't see it anymore.
    /// </summary>
    private const byte PlayerClaimRange = 12;

    /// <summary>
    /// How long a drop is ignored after it could not be picked up or reached.
    /// </summary>
    private static readonly TimeSpan IgnoreDuration = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long bots leave the jewels of a player alone, and the excellent and ancient items for the class of the player.
    /// The player may be in the middle of a fight. The default lifetime of a drop is one minute, so enough time is left for the bots.
    /// </summary>
    private static readonly TimeSpan PrecedenceOfPlayer = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long a bot leaves an excellent or ancient item to the teammate whom it suits best.
    /// </summary>
    private static readonly TimeSpan PrecedenceOfTeammate = TimeSpan.FromSeconds(10);

    private static readonly PickupItemAction PickupAction = new();

    private static readonly HashSet<ItemIdentifier> Jewels =
    [
        ItemConstants.JewelOfChaos,
        ItemConstants.JewelOfBless,
        ItemConstants.JewelOfSoul,
        ItemConstants.JewelOfLife,
        ItemConstants.JewelOfCreation,
        ItemConstants.JewelOfGuardian,
        ItemConstants.Gemstone,
        ItemConstants.JewelOfHarmony,
        ItemConstants.LowerRefineStone,
        ItemConstants.HigherRefineStone,
    ];

    private readonly OfflinePlayer _player;
    private readonly IMuHelperSettings? _config;
    private readonly MovementHandler? _movementHandler;
    private readonly Dictionary<ushort, DateTime> _ignoredDrops = [];

    private ushort? _walkTargetId;
    private int _walksToTarget;

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemPickupHandler"/> class.
    /// </summary>
    /// <param name="player">The offline player.</param>
    /// <param name="config">The MU Helper configuration.</param>
    /// <param name="movementHandler">
    /// The movement handler to walk to drops which are out of pickup reach. Without it, such drops are left alone.
    /// </param>
    public ItemPickupHandler(OfflinePlayer player, IMuHelperSettings? config, MovementHandler? movementHandler = null)
    {
        this._player = player;
        this._config = config;
        this._movementHandler = movementHandler;
    }

    /// <summary>
    /// Scans for and picks up items within a configurable range.
    /// </summary>
    /// <remarks>
    /// The obtain range may be larger than the distance at which the server accepts a pick up
    /// (<see cref="PickupItemAction.MaximumPickupDistance"/>). Requesting such a drop from where the player
    /// stands was refused on every tick, forever; instead the player walks to the nearest wanted drop
    /// first, like the MU Helper of the client does. A drop which stays on the ground after a request
    /// (e.g. no inventory space, not an owner yet) or which can't be reached is ignored for a while.
    /// </remarks>
    /// <param name="mayWalk">
    /// Whether the player may walk to every wanted drop which is out of reach. Otherwise, it only walks to excellent and
    /// ancient items: they are rare, and a player would interrupt a fight for them, too.
    /// </param>
    public async ValueTask PickupItemsAsync(bool mayWalk = true)
    {
        if (this._config is null || this._player.CurrentMap is not { } map)
        {
            return;
        }

        if (!this._config.PickAllItems && !this._config.PickSelectItems)
        {
            return;
        }

        byte range = (byte)Math.Max(this._config.ObtainRange, MinPickupRange);

        // The monsters which the team of a player fights from a distance drop their items there.
        var treasureRange = Math.Max(range, this._player.MinimumHuntingRange);
        var drops = map.GetDropsInRange(this._player.Position, treasureRange);
        var now = DateTime.UtcNow;
        this.ForgetExpiredIgnores(now);

        ILocateable? nearestOutOfReach = null;
        var nearestDistance = double.MaxValue;
        foreach (var drop in drops)
        {
            var isTreasure = drop is DroppedItem { Item: { } item } && Bots.BotEquipmentHandler.IsTreasure(item);
            if ((!isTreasure && !this._player.IsInRange(drop.Position, range))
                || this._ignoredDrops.ContainsKey(drop.Id)
                || !this.ShouldPickUpDrop(drop))
            {
                continue;
            }

            var distance = this._player.GetDistanceTo(drop);
            if (distance <= PickupItemAction.MaximumPickupDistance)
            {
                await PickupAction.PickupItemAsync(this._player, drop.Id).ConfigureAwait(false);
                if (ReferenceEquals(map.GetDrop(drop.Id), drop))
                {
                    this._ignoredDrops[drop.Id] = now + IgnoreDuration;
                }
            }
            else if ((mayWalk || isTreasure) && distance < nearestDistance)
            {
                nearestOutOfReach = drop;
                nearestDistance = distance;
            }
        }

        if (nearestOutOfReach is not null)
        {
            await this.WalkToDropAsync(nearestOutOfReach, now).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Determines whether the bot leaves the drop to the player who owns it, alone or with its party. The player gets the
    /// first chance for every jewel, and for an excellent or ancient item of its class, even if it doesn't have the points
    /// to wear it yet, as long as it stays close to it. That applies to the bots of other parties, too, because everybody may take a drop after a few seconds.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="drop">The drop.</param>
    /// <param name="now">The current time (UTC).</param>
    /// <returns><c>true</c>, if the bot shouldn't take it yet.</returns>
    internal static bool IsLeftToPlayer(OfflinePlayer bot, DroppedItem drop, DateTime now)
        => bot.Account?.IsBot == true
           && now < drop.DroppedAt + PrecedenceOfPlayer
           && IsForPlayer(drop);

    /// <summary>
    /// Determines whether the bot leaves the drop to a teammate close to it, whom it suits better. The time starts after
    /// the player had its chance.
    /// </summary>
    /// <param name="bot">The bot, which would wear the item.</param>
    /// <param name="drop">The drop.</param>
    /// <param name="now">The current time (UTC).</param>
    /// <returns><c>true</c>, if the bot shouldn't take it yet.</returns>
    internal static bool IsLeftToTeammate(OfflinePlayer bot, DroppedItem drop, DateTime now)
        => bot.Account?.IsBot == true
           && bot.Party is { } party
           && Bots.BotEquipmentHandler.IsTreasure(drop.Item)
           && now < drop.DroppedAt + (IsForPlayer(drop) ? PrecedenceOfPlayer : TimeSpan.Zero) + PrecedenceOfTeammate
           && party.PartyList.OfType<OfflinePlayer>().Any(teammate =>
               teammate != bot
               && teammate is { Account.IsBot: true, IsAlive: true }
               && teammate.CurrentMap == bot.CurrentMap
               && teammate.IsInRange(drop.Position, Bots.BotMuHelperSettings.TeamHuntingRange)
               && Bots.BotEquipmentHandler.SuitsBetter(teammate, bot, drop.Item));

    /// <summary>
    /// Determines whether a player has a claim to the drop which it can use: a jewel, or a treasure for its class.
    /// </summary>
    private static bool IsForPlayer(DroppedItem drop)
        => (IsJewel(drop.Item) || Bots.BotEquipmentHandler.IsTreasure(drop.Item))
           && drop.Owners.Any(owner => owner is { Account.IsBot: false, SelectedCharacter.CharacterClass: { } characterClass }
                                       && owner.CurrentMap == drop.CurrentMap
                                       && owner.IsInRange(drop.Position, PlayerClaimRange)
                                       && (IsJewel(drop.Item) || drop.Item.Definition!.QualifiedCharacters.Contains(characterClass)));

    private static bool IsJewel(Item item)
    {
        if (item.Definition is not { } definition)
        {
            return false;
        }

        return Jewels.Contains(new(definition.Number, definition.Group));
    }

    private bool ShouldPickUpDrop(IIdentifiable drop)
    {
        if (this._player.Account?.IsBot == true && drop is DroppedItem { Item: { } questItem } && questItem.IsArchangelQuestItem())
        {
            // Only a player can win the Blood Castle by handing it over to the archangel.
            return false;
        }

        if (drop is DroppedMoney money && !this.CanTakeMoney(money))
        {
            return false;
        }

        if (this._config!.PickAllItems)
        {
            return true;
        }

        if (!this._config.PickSelectItems)
        {
            return false;
        }

        if (drop is DroppedMoney && this._config.PickZen)
        {
            return true;
        }

        if (drop is DroppedItem droppedItem)
        {
            var now = DateTime.UtcNow;
            if (this._player.Account?.IsBot == true && droppedItem.IsOwnerPickupPriorityActive && !droppedItem.IsPlayerAnOwner(this._player))
            {
                return false; // It would be refused, and then ignored for so long that the bot is gone when it may take it.
            }

            return !IsLeftToPlayer(this._player, droppedItem, now)
                   && this.ShouldPickUp(droppedItem.Item)
                   && !IsLeftToTeammate(this._player, droppedItem, now);
        }

        return false;
    }

    /// <summary>
    /// Determines whether picking up the money would give the player anything.
    /// </summary>
    /// <remarks>
    /// A player at the money limit is refused every money drop. Walking to it anyway kept a player near
    /// the limit going back and forth between the money and its fight, every time the drop was no longer
    /// ignored. In a party, another member may take the money, so it's still picked up.
    /// </remarks>
    private bool CanTakeMoney(DroppedMoney money)
    {
        return this._player.Party is not null || MoneyDistribution.CanPay(this._player, money.Amount);
    }

    private bool ShouldPickUp(Item item)
    {
        if (this._config is null)
        {
            return false;
        }

        if (this._config.PickJewel && IsJewel(item))
        {
            // A human's helper takes every jewel - its owner trades, crafts or hoards them later. A bot
            // has no later: it spends Bless, Soul and Life on its own gear and Chaos at the chaos machine,
            // so a Jewel of Creation or a stock-exceeding Soul is a backpack slot it never gets back.
            return this._player.Account?.IsBot != true
                   || Bots.BotJewelHandler.WantsMoreOf(this._player, item);
        }

        var isAncient = item.IsAncient();
        var isExcellent = item.IsExcellent();
        if ((this._config.PickAncient && isAncient) || (this._config.PickExcellent && isExcellent))
        {
            // A human's helper hoards every excellent/ancient piece - its owner sorts the treasure
            // out later. A bot has no later: it cannot trade, so it only takes what it can actually
            // wear as an upgrade; everything else would silt up its backpack until the loot pickup
            // stops.
            return this._player.Account?.IsBot != true
                   || (Bots.BotEquipmentHandler.IsWanted(this._player, item) && !Bots.BotEquipmentHandler.CarriesBetter(this._player, item));
        }

        if (this._config.PickSocketMinimum > 0 && item.SocketCount >= this._config.PickSocketMinimum)
        {
            return true;
        }

        if (this._config.PickUpgradeItems && Bots.BotEquipmentHandler.IsUpgradeFor(this._player, item))
        {
            // The item is class-qualified gear which beats what the bot currently wears - worth picking
            // up; the BotEquipmentHandler will equip it on one of its next passes.
            return true;
        }

        if (this._config.PickUpgradeItems && this._player.Account?.IsBot == true && Bots.BotSkillHandler.WantsSkillItem(this._player, item))
        {
            // The item is an orb or scroll teaching a skill the bot does not know yet and may currently
            // consume - picked up like a human would; the BotSkillHandler consumes it on its next pass.
            // Gated by the same upgrade-items toggle as gear: with loot progression off, orb and scroll
            // skills stay out of reach, just like better gear does.
            return true;
        }

        if (this._config.PickExtraItems && item.Definition is { } definition)
        {
            return this._config.ExtraItemNames.Any(name => definition.Name.ToString()?.Contains(name, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        return false;
    }

    private async ValueTask WalkToDropAsync(ILocateable drop, DateTime now)
    {
        if (this._movementHandler is null || this._player.IsWalking)
        {
            return;
        }

        if (this._walkTargetId != drop.Id)
        {
            this._walkTargetId = drop.Id;
            this._walksToTarget = 0;
        }

        this._walksToTarget++;
        if (this._walksToTarget > MaximumWalksPerDrop
            || !await this._movementHandler.WalkToPositionAsync(drop.Position).ConfigureAwait(false))
        {
            this._ignoredDrops[drop.Id] = now + IgnoreDuration;
            this._walkTargetId = null;
        }
    }

    private void ForgetExpiredIgnores(DateTime now)
    {
        if (this._ignoredDrops.Count == 0)
        {
            return;
        }

        foreach (var (id, until) in this._ignoredDrops.ToList())
        {
            if (until <= now)
            {
                this._ignoredDrops.Remove(id);
            }
        }
    }
}
