// <copyright file="CastleSiegeRequestedBattle.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.CastleSiege;

using MUnique.OpenMU.DataModel.Configuration;

/// <summary>
/// A battle which is held on request, independently of the weekly schedule and the registrations.
/// See <see cref="CastleSiegePlugIn.StartBattleAsync"/>.
/// </summary>
/// <remarks>
/// Only the owner of the castle after a decided battle is stored. When it's over, or was canceled, or the server
/// was restarted meanwhile, the weekly cycle goes on with the registrations, the selected guilds and the
/// structures which it had before.
/// </remarks>
internal sealed class CastleSiegeRequestedBattle
{
    /// <summary>
    /// Gets the identifier of a guild whose alliance attacks.
    /// </summary>
    public required uint AttackingGuildId { get; init; }

    /// <summary>
    /// Gets the identifier of a guild whose alliance defends. It owns the castle when the battle begins.
    /// </summary>
    public required uint DefendingGuildId { get; init; }

    /// <summary>
    /// Gets the time between the request and the start of the battle.
    /// </summary>
    public required TimeSpan Preparation { get; init; }

    /// <summary>
    /// Gets the longest time which the battle takes.
    /// </summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>
    /// Gets the health of the gates and statues at the beginning, in percent of their maximum.
    /// </summary>
    public int StructureHealthPercent { get; init; } = 100;

    /// <summary>
    /// Gets a value indicating whether the battle ends as soon as the attackers took the castle.
    /// </summary>
    public bool EndsWithCapture { get; init; } = true;

    /// <summary>
    /// Gets or sets the place at which the attackers respawn instead of their usual area. It may move while the battle goes on.
    /// </summary>
    public ExitGate? AttackRespawnGate { get; set; }

    /// <summary>
    /// Gets or sets the place at which the defenders respawn instead of their usual area. It may move while the battle goes on.
    /// </summary>
    public ExitGate? DefenseRespawnGate { get; set; }

    /// <summary>
    /// Gets or sets the check whether an attacker beside the crown seals it. Everybody does, if it's <c>null</c>.
    /// </summary>
    public Func<Player, bool>? CanSealCrown { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the attackers took the castle. It's <c>null</c> as long as the battle isn't decided.
    /// </summary>
    public bool? IsCaptured { get; set; }

    /// <summary>
    /// Gets or sets the persistent identifier of the guild which owned the castle when the battle began.
    /// </summary>
    public Guid InitialOwnerGuildId { get; set; }

    /// <summary>
    /// Gets or sets the owner and the economy of the castle before the battle.
    /// </summary>
    public CastleSiegeData? FormerData { get; set; }

    /// <summary>
    /// Gets or sets the structures of the castle before the battle.
    /// </summary>
    public IReadOnlyList<CastleSiegeNpcState> FormerNpcStates { get; set; } = [];
}
