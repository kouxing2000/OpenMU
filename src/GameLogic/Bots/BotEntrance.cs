// <copyright file="BotEntrance.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// The place at which a bot enters the game, instead of the one where it left.
/// </summary>
/// <param name="Map">The map.</param>
/// <param name="Position">The position on the map.</param>
internal sealed record BotEntrance(GameMapDefinition Map, Point Position);
