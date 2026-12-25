// <copyright file="BotGatheringResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// The result of a call for all bots, see <see cref="BotGatheringHandler.GatherAsync"/>.
/// </summary>
/// <param name="IsPossible">Whether the bots can come to the map of the player.</param>
/// <param name="Coming">The number of bots which come.</param>
/// <param name="AtWar">The number of bots which stay behind, because they fight in a guild war.</param>
/// <param name="InPlayerParty">The number of bots which stay behind, because they are in a party with a player.</param>
/// <param name="Busy">The number of bots which stay behind, because they are in an event, wait for it, or sell their goods.</param>
internal sealed record BotGatheringResult(bool IsPossible, int Coming, int AtWar, int InPlayerParty, int Busy);
