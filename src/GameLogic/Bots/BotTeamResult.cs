// <copyright file="BotTeamResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// The result of <see cref="BotTeamHandler.FormAsync"/>.
/// </summary>
/// <param name="Status">Whether it worked, or why not.</param>
/// <param name="Members">The bots which are in the team of the player now.</param>
internal sealed record BotTeamResult(BotTeamStatus Status, IReadOnlyList<OfflinePlayer> Members)
{
    /// <summary>
    /// Gets the members which weren't in the party before.
    /// </summary>
    public IReadOnlyList<OfflinePlayer> Joined { get; init; } = [];

    /// <summary>
    /// Gets the bots which belong to the regular team of the player from now on, see <see cref="BotRegularTeam"/>.
    /// </summary>
    public IReadOnlyList<OfflinePlayer> NewRegulars { get; init; } = [];
}
