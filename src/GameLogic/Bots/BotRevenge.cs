// <copyright file="BotRevenge.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// The revenge of a bot for its death by the hand of a player: pending while <see cref="ExpiresAtUtc"/> is <c>null</c>
/// (the bot has not respawned yet), running once it is set.
/// </summary>
/// <param name="Killer">The player who killed the bot.</param>
/// <param name="DeathPosition">The place of the death.</param>
/// <param name="DeathMap">The map of the death.</param>
/// <param name="ExpiresAtUtc">The time at which the bot gives up.</param>
internal sealed record BotRevenge(Player Killer, Point DeathPosition, GameMapDefinition DeathMap, DateTime? ExpiresAtUtc);
