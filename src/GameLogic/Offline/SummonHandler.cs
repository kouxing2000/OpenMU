// <copyright file="SummonHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Offline;

using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.MuHelper;
using MUnique.OpenMU.GameLogic.PlayerActions.Skills;

/// <summary>
/// Lets the offline player summon the strongest monster it knows, which then fights at its side.
/// </summary>
/// <remarks>
/// It only happens with <see cref="IMuHelperSettings.AutoSelectBuffs"/> (server-side bots), because the
/// settings of a human player have no slot for it.
/// </remarks>
public sealed class SummonHandler
{
    /// <summary>
    /// A monster which dies at once shouldn't cost the player all of its mana.
    /// </summary>
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(10);

    private static readonly TargetedSkillDefaultPlugin DefaultPlugin = new();

    private readonly OfflinePlayer _player;
    private readonly IMuHelperSettings? _config;

    private DateTime _nextSummonAtUtc = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="SummonHandler"/> class.
    /// </summary>
    /// <param name="player">The offline player.</param>
    /// <param name="config">The MU Helper configuration.</param>
    public SummonHandler(OfflinePlayer player, IMuHelperSettings? config)
    {
        this._player = player;
        this._config = config;
    }

    /// <summary>
    /// Gets a value indicating whether the summoned monster has nothing to do: in town, and where the players fight
    /// in teams of equal size.
    /// </summary>
    private bool IsUnwanted => this._player.IsAtSafezone() || this._player.SiegeOrder is not null || this._player.SoccerMatch is not null;

    /// <summary>
    /// Sends the summoned monster away when it has nothing to do anymore.
    /// </summary>
    public async ValueTask DismissIfUnwantedAsync()
    {
        if (this._config is { AutoSelectBuffs: true } && this._player.Summon is not null && this.IsUnwanted)
        {
            await this._player.RemoveSummonAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Summons the monster, if the player knows how to do that and has none.
    /// </summary>
    /// <param name="isWorthIt">Determines whether there is anything to fight. It's only asked when everything else is fine.</param>
    /// <returns>True, if the loop can continue to the next step; False, if a monster was summoned and the tick should end.</returns>
    public async ValueTask<bool> PerformSummonAsync(Func<bool> isWorthIt)
    {
        if (this._config is not { AutoSelectBuffs: true }
            || DateTime.UtcNow < this._nextSummonAtUtc
            || this._player.Summon is not null
            || this.IsUnwanted
            || this.GetBestSummon() is not { Skill: { } skill } skillEntry
            || !this._player.HasEnoughResources(skillEntry)
            || !isWorthIt())
        {
            return true;
        }

        // The skill plugin refuses it silently, e.g. where the mini game doesn't allow it. That must not end every
        // tick here, so the result is checked, and the next try has to wait in any case.
        this._nextSummonAtUtc = DateTime.UtcNow.Add(MinimumInterval);
        await DefaultPlugin.PerformSkillAsync(this._player, this._player, (ushort)skill.Number).ConfigureAwait(false);
        return this._player.Summon is null;
    }

    /// <summary>
    /// Gets the skill for the strongest monster. They are numbered by their strength.
    /// </summary>
    private SkillEntry? GetBestSummon()
        => this._player.SkillList?.Skills
            .Where(entry => entry.Skill is { SkillType: SkillType.SummonMonster } skill && this._player.CompliesRequirements(skill))
            .MaxBy(entry => entry.Skill!.Number);
}
