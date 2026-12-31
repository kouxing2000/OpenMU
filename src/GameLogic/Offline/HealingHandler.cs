// <copyright file="HealingHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Offline;

using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.MuHelper;
using MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;
using MUnique.OpenMU.GameLogic.Views.World;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Handles health recovery for the offline player and their party.
/// </summary>
public sealed class HealingHandler
{
    /// <summary>
    /// The health potions the offline player drinks, best first. Also the shopping list a bot restocks
    /// from (see <c>BotShoppingHandler</c>): buying what it does not drink, or not buying what it does,
    /// is how a bot ends up starving next to a full merchant.
    /// </summary>
    internal static readonly ItemIdentifier[] HealthPotionPriority =
    [
        ItemConstants.LargeHealingPotion,
        ItemConstants.MediumHealingPotion,
        ItemConstants.SmallHealingPotion,
        ItemConstants.Apple,
    ];

    /// <summary>
    /// The mana potions the offline player drinks, best first. <see cref="HealthPotionPriority"/>.
    /// </summary>
    internal static readonly ItemIdentifier[] ManaPotionPriority =
    [
        ItemConstants.LargeManaPotion,
        ItemConstants.MediumManaPotion,
        ItemConstants.SmallManaPotion,
    ];

    /// <summary>Drink a mana potion once mana falls below this share, so casters can keep casting.</summary>
    private const int ManaThresholdPercent = 30;

    /// <summary>A bot refills the shield of a party member once it falls below this share.</summary>
    private const int ShieldThresholdPercent = 30;

    /// <summary>
    /// A bot keeps this share of its ability points for its other skills, when it refills shields. A shield is
    /// used up all the time during a fight, so it would never have points left otherwise.
    /// </summary>
    private const int ReservedAbilityPercent = 50;

    private static readonly ItemConsumeAction ConsumeAction = new();

    private readonly OfflinePlayer _player;
    private readonly IMuHelperSettings? _config;

    /// <summary>
    /// Initializes a new instance of the <see cref="HealingHandler"/> class.
    /// </summary>
    /// <param name="player">The offline player.</param>
    /// <param name="config">The MU helper settings.</param>
    public HealingHandler(OfflinePlayer player, IMuHelperSettings? config)
    {
        this._player = player;
        this._config = config;
    }

    private bool IsBot => this._player.Account?.IsBot == true;

    /// <summary>
    /// Performs health recovery actions for the player and their party.
    /// </summary>
    /// <returns><c>true</c>, if the player cast a skill for it. A potion doesn't take any time.</returns>
    public async ValueTask<bool> PerformHealthRecoveryAsync()
    {
        if (this._config is null || this._player.Attributes is null)
        {
            return false;
        }

        // Regeneration can't be cast in the safezone (except in mini games), but potions still work.
        if (this._player.IsAtSafezone() && this._player.CurrentMiniGame is null)
        {
            await this.PerformSelfPotionRecoveryAsync().ConfigureAwait(false);
            return false;
        }

        var hasHealed = await this.PerformSelfHealingAsync().ConfigureAwait(false);
        if (hasHealed && this.IsBot)
        {
            return true;
        }

        return await this.PerformPartyHealingAsync().ConfigureAwait(false) || hasHealed;
    }

    private static double GetPercent(IAttackable target, AttributeDefinition current, AttributeDefinition maximum)
        => target.Attributes is { } attributes && attributes[maximum] > 0
            ? attributes[current] * 100.0 / attributes[maximum]
            : 100;

    private async ValueTask<bool> PerformSelfHealingAsync()
    {
        if (this.IsHealthBelowThreshold(this._player, this._config!.HealThresholdPercent))
        {
            var healSkill = this.FindRegenerationSkill(Stats.CurrentHealth);
            if (healSkill is not null
                && this._config.AutoHeal
                && await this.TryHealAsync(this._player, healSkill).ConfigureAwait(false))
            {
                return true;
            }
        }

        await this.PerformSelfPotionRecoveryAsync().ConfigureAwait(false);
        return false;
    }

    private async ValueTask PerformSelfPotionRecoveryAsync()
    {
        if (this._config!.UseHealPotion && this.IsHealthBelowThreshold(this._player, this._config.PotionThresholdPercent))
        {
            await this.UseHealthPotionAsync().ConfigureAwait(false);
            return;
        }

        if (this._config.UseManaPotion && this.IsManaBelowThreshold())
        {
            await this.UsePotionAsync(ManaPotionPriority).ConfigureAwait(false);
        }
    }

    private bool IsManaBelowThreshold()
    {
        if (this._player.Attributes is not { } attributes)
        {
            return false;
        }

        double mana = attributes[Stats.CurrentMana];
        double maxMana = attributes[Stats.MaximumMana];
        return maxMana > 0 && (mana * 100.0 / maxMana) <= ManaThresholdPercent;
    }

    private async ValueTask<bool> PerformPartyHealingAsync()
    {
        if (!this._config!.AutoHealParty || this._player.Party is not { } party)
        {
            return false;
        }

        var members = party.PartyList
            .OfType<Player>()
            .Where(member => member == this._player || (member.IsActive() && this._player.IsInRange(member, this._config!.HuntingRange)))
            .ToList();
        var needsHealth = members
            .Where(member => member != this._player && this.IsHealthBelowThreshold(member, this._config!.HealPartyThresholdPercent))
            .OrderBy(member => GetPercent(member, Stats.CurrentHealth, Stats.MaximumHealth))
            .ToList();
        if (needsHealth.Count == 0)
        {
            return await this.PerformShieldRecoveryAsync(members).ConfigureAwait(false);
        }

        if (this.FindRegenerationSkill(Stats.CurrentHealth) is not { } healSkill)
        {
            return false;
        }

        // A bot is no faster than a human: it heals one after the other, the weakest first.
        var hasHealed = false;
        foreach (var member in needsHealth.Take(this.IsBot ? 1 : needsHealth.Count))
        {
            hasHealed |= await this.TryHealAsync(member, healSkill).ConfigureAwait(false);
        }

        return hasHealed;
    }

    /// <summary>
    /// Refills the emptiest shield of the party, when nobody needs health. It's a skill of its own, which doesn't
    /// restore any health. The MU helper of a player doesn't use it, so only bots do.
    /// </summary>
    /// <param name="members">The members of the party which are near, including the player.</param>
    private async ValueTask<bool> PerformShieldRecoveryAsync(IEnumerable<Player> members)
    {
        if (!this.IsBot
            || this.IsHealthBelowThreshold(this._player, this._config!.HealThresholdPercent)
            || GetPercent(this._player, Stats.CurrentAbility, Stats.MaximumAbility) < ReservedAbilityPercent
            || this.FindRegenerationSkill(Stats.CurrentShield) is not { } shieldSkill)
        {
            return false;
        }

        var target = members
            .Where(member => GetPercent(member, Stats.CurrentShield, Stats.MaximumShield) < ShieldThresholdPercent)
            .MinBy(member => GetPercent(member, Stats.CurrentShield, Stats.MaximumShield));
        return target is not null && await this.TryHealAsync(target, shieldSkill).ConfigureAwait(false);
    }

    /// <summary>
    /// Heals the target with the skill. A bot pays for it like a player who casts it.
    /// </summary>
    /// <returns><c>true</c>, if the skill was cast.</returns>
    private async ValueTask<bool> TryHealAsync(Player target, SkillEntry healSkill)
    {
        if (this.IsBot
            && !await this._player.TryConsumeForSkillAsync(healSkill).ConfigureAwait(false))
        {
            return false;
        }

        await this._player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(
            p => p.ShowSkillAnimationAsync(this._player, target, healSkill.Skill!, true),
            includeThis: true).ConfigureAwait(false);
        await target.ApplyRegenerationAsync(this._player, healSkill).ConfigureAwait(false);
        return true;
    }

    private bool IsHealthBelowThreshold(IAttackable target, int thresholdPercent)
        => GetPercent(target, Stats.CurrentHealth, Stats.MaximumHealth) <= thresholdPercent;

    private ValueTask UseHealthPotionAsync() => this.UsePotionAsync(HealthPotionPriority);

    private async ValueTask UsePotionAsync(ItemIdentifier[] priority)
    {
        if (this._player.Inventory is null)
        {
            return;
        }

        foreach (var identifier in priority)
        {
            var potion = this._player.Inventory.Items
                .FirstOrDefault(i => i.Definition?.Group == identifier.Group
                                     && i.Definition.Number == identifier.Number);
            if (potion is not null)
            {
                await ConsumeAction.HandleConsumeRequestAsync(
                    this._player, potion.ItemSlot, potion.ItemSlot, FruitUsage.Undefined).ConfigureAwait(false);
                return;
            }
        }
    }

    /// <summary>
    /// Finds the skill which restores the given attribute. An elf knows one for the health and, from level 220 on,
    /// another one for the shield, and both are of the same type.
    /// </summary>
    private SkillEntry? FindRegenerationSkill(AttributeDefinition restoredAttribute)
        => this._player.SkillList?.Skills.FirstOrDefault(entry =>
            entry.Skill is { SkillType: SkillType.Regeneration, MagicEffectDef: { } effect }
            && effect.PowerUpDefinitions.Any(powerUp => powerUp.TargetAttribute == restoredAttribute));
}