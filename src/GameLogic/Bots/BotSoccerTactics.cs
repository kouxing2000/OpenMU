// <copyright file="BotSoccerTactics.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// The knowledge of the bots about soccer: how the ball gets closer to a goal, and where to stand
/// without the ball. It has no state, and knows nothing about the players.
/// </summary>
internal static class BotSoccerTactics
{
    /// <summary>
    /// The highest distance to the ball from which a bot kicks it without a skill.
    /// </summary>
    internal const int KickRange = 2;

    /// <summary>
    /// The highest distance to the ball from which a bot kicks it with a skill, even if the skill reaches further.
    /// </summary>
    internal const int MaximumKickRange = 6;

    /// <summary>
    /// The distance of the ball to the own goal at which the goalkeeper leaves the goal line.
    /// </summary>
    internal const int KeeperRange = 5;

    /// <summary>
    /// The distance to the ball at which an opponent gets attacked.
    /// </summary>
    private const int FightRangeAroundBall = 4;

    /// <summary>
    /// The distance to a player at which an opponent gets attacked, no matter where the ball is.
    /// </summary>
    private const int FightRangeAroundPlayer = 2;

    /// <summary>
    /// How much a tile of the way to the ball counts, compared to a tile by which the ball gets closer to the goal.
    /// </summary>
    private const double WayWeight = 0.6;

    /// <summary>
    /// The places across the field of the players who don't have the ball, relative to its middle.
    /// </summary>
    private static readonly int[] Lanes = [0, -4, 4, -2, 2, -6, 6, -3, 3, -5, 5];

    /// <summary>
    /// Finds the best kick: one which brings the ball closer to the goal of the opponents, never into
    /// the own one, and from a place which isn't far away.
    /// </summary>
    /// <param name="grid">The grid of the terrain, see <see cref="GameMapTerrain.AIgrid"/>.</param>
    /// <param name="ball">The position of the ball.</param>
    /// <param name="player">The position of the player.</param>
    /// <param name="ownGoal">The own goal.</param>
    /// <param name="targetGoal">The goal of the opponents.</param>
    /// <param name="range">The highest distance from which the player kicks the ball.</param>
    /// <param name="withSkill">Whether the player kicks the ball with a skill, so that it flies further.</param>
    /// <param name="getInaccuracy">Gets a small number which is added to the value of a kick, so that
    /// not all bots do the same.</param>
    /// <returns>The kick, or <c>null</c> if the ball can't be reached.</returns>
    public static BotSoccerKick? FindKick(byte[,] grid, Point ball, Point player, Rectangle ownGoal, Rectangle targetGoal, int range, bool withSkill, Func<double>? getInaccuracy = null)
    {
        // The value of a kick without the way to its place, for each of the directions.
        var kicks = new Dictionary<Direction, (Point Target, double Value)?>();
        BotSoccerKick? best = null;
        var bestValue = double.MaxValue;
        for (var x = ball.X - range; x <= ball.X + range; x++)
        {
            for (var y = ball.Y - range; y <= ball.Y + range; y++)
            {
                if (!IsFree(grid, x, y))
                {
                    continue;
                }

                var place = new Point((byte)x, (byte)y);
                var direction = place.GetDirectionTo(ball);
                if (!kicks.TryGetValue(direction, out var kick))
                {
                    var target = SoccerBall.GetKickTarget(grid, ball, direction, withSkill);
                    kick = target == ball || target.IsWithinBoundsOf(ownGoal)
                        ? null
                        : (target, GetDistanceToGoal(target, targetGoal) + (getInaccuracy?.Invoke() ?? 0));
                    kicks.Add(direction, kick);
                }

                if (kick is { } possibleKick
                    && possibleKick.Value + (WayWeight * GetSteps(player, place)) is var value
                    && value < bestValue)
                {
                    bestValue = value;
                    best = new BotSoccerKick(place, possibleKick.Target);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Determines whether the player should kick the ball right from where it stands.
    /// </summary>
    /// <param name="grid">The grid of the terrain, see <see cref="GameMapTerrain.AIgrid"/>.</param>
    /// <param name="ball">The position of the ball.</param>
    /// <param name="player">The position of the player.</param>
    /// <param name="ownGoal">The own goal.</param>
    /// <param name="targetGoal">The goal of the opponents.</param>
    /// <param name="range">The highest distance from which the player kicks the ball.</param>
    /// <param name="withSkill">Whether the player kicks the ball with a skill, so that it flies further.</param>
    /// <returns><c>true</c>, if the ball gets clearly closer to the goal of the opponents that way; otherwise, <c>false</c>.</returns>
    public static bool IsGoodPlaceToKick(byte[,] grid, Point ball, Point player, Rectangle ownGoal, Rectangle targetGoal, int range, bool withSkill)
    {
        if (player == ball || GetSteps(player, ball) > range)
        {
            return false;
        }

        var target = SoccerBall.GetKickTarget(grid, ball, player.GetDirectionTo(ball), withSkill);
        return !target.IsWithinBoundsOf(ownGoal)
               && GetDistanceToGoal(ball, targetGoal) - GetDistanceToGoal(target, targetGoal) >= 1;
    }

    /// <summary>
    /// Determines whether an opponent is worth an attack: when they are after the ball, or right next to the player.
    /// </summary>
    /// <param name="player">The position of the player.</param>
    /// <param name="opponent">The position of the opponent.</param>
    /// <param name="ball">The position of the ball.</param>
    /// <returns><c>true</c>, if the opponent is worth an attack; otherwise, <c>false</c>.</returns>
    public static bool IsWorthAttacking(Point player, Point opponent, Point ball)
        => GetSteps(opponent, ball) <= FightRangeAroundBall || GetSteps(player, opponent) <= FightRangeAroundPlayer;

    /// <summary>
    /// Gets the place of a player for the kick-off, in the own half of the field.
    /// </summary>
    /// <param name="grid">The grid of the terrain, see <see cref="GameMapTerrain.AIgrid"/>.</param>
    /// <param name="ownGoal">The own goal.</param>
    /// <param name="targetGoal">The goal of the opponents.</param>
    /// <param name="index">The zero-based index of the player in the team. The last one of a team with a goalkeeper has none.</param>
    /// <param name="isKeeper">Whether the player is the goalkeeper.</param>
    /// <returns>The place.</returns>
    public static Point GetKickOffPlace(byte[,] grid, Rectangle ownGoal, Rectangle targetGoal, int index, bool isKeeper)
    {
        return isKeeper
            ? GetPlace(grid, ownGoal, targetGoal, 0.09, 0)
            : GetPlace(grid, ownGoal, targetGoal, index % 2 == 0 ? 0.42 : 0.28, Lanes[index % Lanes.Length]);
    }

    /// <summary>
    /// Gets the place of the goalkeeper: on the goal line, on the side of the ball.
    /// </summary>
    /// <param name="grid">The grid of the terrain, see <see cref="GameMapTerrain.AIgrid"/>.</param>
    /// <param name="ball">The position of the ball.</param>
    /// <param name="ownGoal">The own goal.</param>
    /// <param name="targetGoal">The goal of the opponents.</param>
    /// <returns>The place.</returns>
    public static Point GetKeeperPlace(byte[,] grid, Point ball, Rectangle ownGoal, Rectangle targetGoal)
        => GetPlace(grid, ownGoal, targetGoal, 0.09, Math.Clamp(GetCoordinates(ball, ownGoal, targetGoal).Across, -1, 1));

    /// <summary>
    /// Gets the place of a player who supports the ones at the ball: behind the ball, in an own lane.
    /// </summary>
    /// <param name="grid">The grid of the terrain, see <see cref="GameMapTerrain.AIgrid"/>.</param>
    /// <param name="ball">The position of the ball.</param>
    /// <param name="ownGoal">The own goal.</param>
    /// <param name="targetGoal">The goal of the opponents.</param>
    /// <param name="index">The zero-based index of the player among the supporting ones.</param>
    /// <returns>The place.</returns>
    public static Point GetSupportPlace(byte[,] grid, Point ball, Rectangle ownGoal, Rectangle targetGoal, int index)
    {
        var (along, across) = GetCoordinates(ball, ownGoal, targetGoal);
        var lane = Lanes[(index + 1) % Lanes.Length];
        return GetPlace(grid, ownGoal, targetGoal, Math.Clamp(along - 0.1 - (0.07 * index), 0.14, 0.86), (across / 2) + lane);
    }

    /// <summary>
    /// Gets the number of players of a team who go for the ball at the same time.
    /// </summary>
    /// <param name="teamSize">The number of players of the team.</param>
    /// <returns>The number of players.</returns>
    public static int GetChaserCount(int teamSize) => teamSize switch
    {
        <= 3 => 1,
        <= 7 => 2,
        _ => 3,
    };

    /// <summary>
    /// Gets the distance between the position and the middle of the goal; 0 inside of the goal.
    /// </summary>
    /// <param name="position">The position.</param>
    /// <param name="goal">The goal.</param>
    /// <returns>The distance.</returns>
    public static double GetDistanceToGoal(Point position, Rectangle goal)
    {
        if (position.IsWithinBoundsOf(goal))
        {
            return 0;
        }

        var (x, y) = GetCenter(goal);
        return Math.Sqrt(((position.X - x) * (position.X - x)) + ((position.Y - y) * (position.Y - y)));
    }

    /// <summary>
    /// Gets the number of steps between two positions, without obstacles.
    /// </summary>
    /// <param name="from">The first position.</param>
    /// <param name="to">The second position.</param>
    /// <returns>The number of steps.</returns>
    public static int GetSteps(Point from, Point to) => Math.Max(Math.Abs(from.X - to.X), Math.Abs(from.Y - to.Y));

    private static (double X, double Y) GetCenter(Rectangle rectangle)
        => ((rectangle.X1 + rectangle.X2) / 2.0, (rectangle.Y1 + rectangle.Y2) / 2.0);

    /// <summary>
    /// Gets the position on the field: along the line between the goals, from 0 (own goal) to 1, and
    /// the tiles across to it.
    /// </summary>
    private static (double Along, double Across) GetCoordinates(Point position, Rectangle ownGoal, Rectangle targetGoal)
    {
        var (ownX, ownY) = GetCenter(ownGoal);
        var (targetX, targetY) = GetCenter(targetGoal);
        var (lengthX, lengthY) = (targetX - ownX, targetY - ownY);
        var length = Math.Sqrt((lengthX * lengthX) + (lengthY * lengthY));
        var (x, y) = (position.X - ownX, position.Y - ownY);
        return (((x * lengthX) + (y * lengthY)) / (length * length), ((y * lengthX) - (x * lengthY)) / length);
    }

    private static Point GetPlace(byte[,] grid, Rectangle ownGoal, Rectangle targetGoal, double along, double across)
    {
        var (ownX, ownY) = GetCenter(ownGoal);
        var (targetX, targetY) = GetCenter(targetGoal);
        var (lengthX, lengthY) = (targetX - ownX, targetY - ownY);
        var length = Math.Sqrt((lengthX * lengthX) + (lengthY * lengthY));

        // Outside of the field, the place moves towards its middle line.
        for (var width = across; ; width -= Math.Sign(width))
        {
            var x = (int)Math.Round(ownX + (along * lengthX) - (width * lengthY / length));
            var y = (int)Math.Round(ownY + (along * lengthY) + (width * lengthX / length));
            if (IsFree(grid, x, y) || Math.Abs(width) < 1)
            {
                return new Point((byte)Math.Clamp(x, 0, byte.MaxValue), (byte)Math.Clamp(y, 0, byte.MaxValue));
            }
        }
    }

    private static bool IsFree(byte[,] grid, int x, int y)
        => x is >= 0 and <= byte.MaxValue && y is >= 0 and <= byte.MaxValue && grid[x, y] == 1;
}
