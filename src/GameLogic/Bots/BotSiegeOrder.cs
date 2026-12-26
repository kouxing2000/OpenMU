// <copyright file="BotSiegeOrder.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// The order of a bot to take part in a castle siege, given by <see cref="BotSiegeHandler"/> and carried
/// out by <see cref="BotNavigator"/> and the combat handler.
/// </summary>
internal sealed class BotSiegeOrder
{
    private const byte MinimumStructureRange = 2;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotSiegeOrder"/> class.
    /// </summary>
    /// <param name="siege">The siege.</param>
    /// <param name="bot">The bot.</param>
    /// <param name="isAttacker">Whether the bot belongs to the attackers.</param>
    /// <param name="index">The number of the bot within its side.</param>
    public BotSiegeOrder(BotSiege siege, OfflinePlayer bot, bool isAttacker, int index)
    {
        this.Siege = siege;
        this.Bot = bot;
        this.IsAttacker = isAttacker;
        this.Index = index;
    }

    /// <summary>
    /// Gets the siege.
    /// </summary>
    public BotSiege Siege { get; }

    /// <summary>
    /// Gets the bot.
    /// </summary>
    public OfflinePlayer Bot { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot belongs to the attackers. It changes when the castle was
    /// taken, and the battle goes on.
    /// </summary>
    public bool IsAttacker { get; set; }

    /// <summary>
    /// Gets or sets the number of the bot within its side, by which the bots spread out.
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot is in the team of a player. It follows the player instead of
    /// getting tasks, and just fights the opponents.
    /// </summary>
    public bool IsEscort { get; set; }

    /// <summary>
    /// Gets or sets the line which the bot defends: the index of a line of gates, or the number of lines for
    /// the hall with the crown.
    /// </summary>
    public int Post { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot still has to be brought to its post, because the
    /// closed gates are in its way.
    /// </summary>
    public bool IsDeploying { get; set; }

    /// <summary>
    /// Gets or sets what the bot does right now, or <c>null</c> if it waits.
    /// </summary>
    public BotSiegeTask? Task { get; set; }

    /// <summary>
    /// Gets or sets the attack range of the bot, which is updated by the combat handler.
    /// </summary>
    public byte AttackRange { get; set; } = 1;

    /// <summary>
    /// Gets or sets a value indicating whether the bot reaches the attackers on the other side of a closed gate.
    /// </summary>
    public bool HitsOverGate { get; set; }

    /// <summary>
    /// Gets the range in which the bot hits a structure. Because these are wider than a player, there is
    /// some more room for those of the close combat.
    /// </summary>
    public byte StructureRange => Math.Max(this.AttackRange, MinimumStructureRange);
}
