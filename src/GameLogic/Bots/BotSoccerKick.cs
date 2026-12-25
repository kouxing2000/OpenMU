// <copyright file="BotSoccerKick.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.Pathfinding;

/// <summary>
/// A kick of the ball which a bot could make, see <see cref="BotSoccerTactics.FindKick"/>.
/// </summary>
/// <param name="StandingPlace">The place from which the ball is kicked.</param>
/// <param name="Target">The position to which the ball moves.</param>
internal sealed record BotSoccerKick(Point StandingPlace, Point Target);
