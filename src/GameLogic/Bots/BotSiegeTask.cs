// <copyright file="BotSiegeTask.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.CastleSiege.NPC;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// What a bot does in a castle siege right now.
/// </summary>
/// <param name="Place">The place at which the bot should be.</param>
/// <param name="HoldsPlace">Whether the bot stays exactly at the place, e.g. on a switch, and doesn't go after opponents.</param>
/// <param name="Entrance">The gate which the bot enters as soon as it's at the place.</param>
/// <param name="Structure">The structure which the bot destroys when no opponent is around.</param>
internal sealed record BotSiegeTask(Point Place, bool HoldsPlace = false, EnterGate? Entrance = null, CastleSiegeAttackableNpc? Structure = null);
