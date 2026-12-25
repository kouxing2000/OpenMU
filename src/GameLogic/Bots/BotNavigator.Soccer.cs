// <copyright file="BotNavigator.Soccer.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Views.World;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The behavior of a bot in a soccer match.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// The number of the animation of a normal attack.
    /// </summary>
    private const byte KickAnimation = 120;

    /// <summary>
    /// The least time in milliseconds between two kicks of a bot.
    /// </summary>
    private const int MinimumKickPause = 900;

    /// <summary>
    /// The highest time in milliseconds between two kicks of a bot.
    /// </summary>
    private const int MaximumKickPause = 1500;

    /// <summary>
    /// The highest number of tiles by which a bot misjudges the value of a kick.
    /// </summary>
    private const double MaximumInaccuracy = 1.5;

    private BotSoccerMatch? _soccerMatch;
    private DateTime _nextKickUtc;

    /// <summary>
    /// Lets the bot play soccer: it goes to the field, kicks the ball towards the goal of the opponents,
    /// guards the own goal, or supports the ones at the ball.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot takes part in a match, so that its own routine has to wait.</returns>
    internal async ValueTask<bool> TryPlaySoccerAsync(GameMap map, CancellationToken cancellationToken)
    {
        if (this._player.SoccerMatch is not { } match)
        {
            this._soccerMatch = null;
            return false;
        }

        // Standing in the goal is not "stuck".
        this._lastMoveUtc = DateTime.UtcNow;
        if (!ReferenceEquals(this._soccerMatch, match))
        {
            this._soccerMatch = match;
            this._player.HuntingSpot = null;
            this.AbandonErrands();
        }

        if (!match.IsActive)
        {
            // The bot is about to be sent back to where it was.
            return true;
        }

        if (!ReferenceEquals(map, match.Map))
        {
            var place = match.GetKickOffPlace(this._player);
            await this._player.WarpToAsync(new ExitGate { Map = match.Map.Definition, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false);
            return true;
        }

        if (this._player.IsWalking || match.Ball is not { } ball)
        {
            return true;
        }

        if (DateTime.UtcNow < match.KickOffUtc)
        {
            await this.RunToAsync(map, match.GetKickOffPlace(this._player), cancellationToken).ConfigureAwait(false);
        }
        else if (match.GetPlaceWithoutBall(this._player, ball.Position) is { } placeWithoutBall)
        {
            await this.RunToAsync(map, placeWithoutBall, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this.PlayBallAsync(map, match, ball, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private async ValueTask PlayBallAsync(GameMap map, BotSoccerMatch match, SoccerBall ball, CancellationToken cancellationToken)
    {
        var grid = map.Terrain.AIgrid;
        var (ownGoal, targetGoal) = (match.GetOwnGoal(this._player), match.GetTargetGoal(this._player));
        var ballPosition = ball.Position;
        var kick = BotSoccerTactics.FindKick(grid, ballPosition, this._player.Position, ownGoal, targetGoal, () => Rand.NextInt(0, 100) / 100.0 * MaximumInaccuracy);
        if (kick?.StandingPlace == this._player.Position
            || BotSoccerTactics.IsGoodPlaceToKick(grid, ballPosition, this._player.Position, ownGoal, targetGoal))
        {
            if (DateTime.UtcNow >= this._nextKickUtc)
            {
                this._nextKickUtc = DateTime.UtcNow.AddMilliseconds(Rand.NextInt(MinimumKickPause, MaximumKickPause + 1));
                await this.KickAsync(ball).ConfigureAwait(false);
            }

            return;
        }

        await this.RunToAsync(map, kick?.StandingPlace ?? ballPosition, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask KickAsync(SoccerBall ball)
    {
        this._player.Rotation = this._player.GetDirectionTo(ball);
        await this._player.ForEachWorldObserverAsync<IShowAnimationPlugIn>(
            p => p.ShowAnimationAsync(this._player, KickAnimation, ball, this._player.Rotation),
            includeThis: true).ConfigureAwait(false);
        await ball.AttackByAsync(this._player, null, false).ConfigureAwait(false);
    }

    private async ValueTask RunToAsync(GameMap map, Point place, CancellationToken cancellationToken)
    {
        // The ball moves all the time, so an old route is of no use.
        this._travelPath = null;
        await this.TravelTowardAsync(map, place, cancellationToken).ConfigureAwait(false);
    }
}
