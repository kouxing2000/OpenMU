// <copyright file="SoccerBall.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.NPC;

using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.GameLogic.Views.World;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.PlugIns;
using Nito.AsyncEx;

/// <summary>
/// The implementation of a soccer ball.
/// They can be attacked, but take no damage. Instead, they move into the direction in which they got hit.
/// </summary>
public sealed class SoccerBall : NonPlayerCharacter, IAttackable, IMovable
{
    /// <summary>
    /// How long one kick takes. Several hits of the same attacker within that time, like the arrows of a
    /// Triple Shot, are one kick. Otherwise, the ball would fly across half of the field.
    /// </summary>
    private static readonly TimeSpan KickDuration = TimeSpan.FromMilliseconds(400);

    private readonly AsyncLock _moveLock = new();
    private (IAttacker Attacker, DateTime AtUtc)? _lastKick;

    /// <summary>
    /// Initializes a new instance of the <see cref="SoccerBall"/> class.
    /// </summary>
    /// <param name="spawnInfo">The spawn information.</param>
    /// <param name="stats">The stats.</param>
    /// <param name="map">The map on which this instance will spawn.</param>
    public SoccerBall(MonsterSpawnArea spawnInfo, MonsterDefinition stats, GameMap map)
        : base(spawnInfo, stats, map)
    {
        this.MagicEffectList = new MagicEffectsList(this);
        this.Attributes = new AttributeSystem(Enumerable.Empty<IAttribute>(), Enumerable.Empty<IAttribute>(), Enumerable.Empty<AttributeRelationship>());
    }

    /// <summary>
    /// Occurs when it has been moved.
    /// </summary>
    public event AsyncEventHandler<(Point From, Point To)>? Moved;

    /// <inheritdoc />
    public event EventHandler<DeathInformation>? Died
    {
        add
        {
            // The event is never raised, so there is nothing to subscribe to.
        }

        remove
        {
            // The event is never raised, so there is nothing to unsubscribe from.
        }
    }

    /// <inheritdoc />
    public IAttributeSystem Attributes { get; }

    /// <inheritdoc />
    public MagicEffectsList MagicEffectList { get; }

    /// <inheritdoc />
    public bool IsAlive => true;

    /// <inheritdoc />
    public bool IsTeleporting => false;

    /// <inheritdoc />
    public DeathInformation? LastDeath => null;

    /// <inheritdoc />
    public async ValueTask<HitInfo?> AttackByAsync(IAttacker attacker, SkillEntry? skill, bool isCombo, double damageFactor = 1.0, bool? isFinalStreakHit = null)
    {
        var now = DateTime.UtcNow;
        if (this._lastKick is { } lastKick && ReferenceEquals(lastKick.Attacker, attacker) && now - lastKick.AtUtc < KickDuration)
        {
            return null;
        }

        this._lastKick = (attacker, now);
        var direction = attacker.GetDirectionTo(this);
        await this.MoveToDirectionAsync(direction, skill is { }).ConfigureAwait(false);
        return null;
    }

    /// <inheritdoc />
    public ValueTask ApplyDamageAsync(IAttacker attacker, uint damage, DamageAttributes damageAttributes)
    {
        // A ball doesn't attack, reflect, get poisoned or bleed.
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask KillInstantlyAsync()
    {
        throw new NotImplementedException();
    }

    /// <inheritdoc />
    public async ValueTask MoveAsync(Point target)
    {
        var old = this.Position;
        await this.CurrentMap.MoveAsync(this, target, this._moveLock, MoveType.Instant).ConfigureAwait(false);
        if (this.Moved is { } eventHandler)
        {
            await eventHandler((From: old, To: target)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets the position to which a ball moves when it's kicked. It bounces off the walls: without that, a
    /// ball at a wall could only be moved along it into a corner, and nobody could get it out of there,
    /// because it always moves away from the player who kicks it.
    /// </summary>
    /// <param name="grid">The grid of the terrain, see <see cref="GameMapTerrain.AIgrid"/>.</param>
    /// <param name="position">The position of the ball.</param>
    /// <param name="direction">The direction of the kick.</param>
    /// <param name="withSkill">Whether the ball is hit by a skill, so that it flies further.</param>
    /// <returns>The new position.</returns>
    internal static Point GetKickTarget(byte[,] grid, Point position, Direction direction, bool withSkill)
    {
        var origin = new Point(100, 100);
        var next = origin.CalculateTargetPoint(direction);
        var stepX = next.X - origin.X;
        var stepY = next.Y - origin.Y;
        for (var i = 0; i < (withSkill ? 3 : 2); i++)
        {
            if (!IsFree(position.X + stepX, position.Y + stepY))
            {
                var isBlockedX = !IsFree(position.X + stepX, position.Y);
                var isBlockedY = !IsFree(position.X, position.Y + stepY);
                var isCorner = isBlockedX == isBlockedY;
                stepX = isBlockedX || isCorner ? -stepX : stepX;
                stepY = isBlockedY || isCorner ? -stepY : stepY;
                if (!IsFree(position.X + stepX, position.Y + stepY))
                {
                    break;
                }
            }

            position = new Point((byte)(position.X + stepX), (byte)(position.Y + stepY));
        }

        return position;

        bool IsFree(int x, int y) => x is >= 0 and <= byte.MaxValue && y is >= 0 and <= byte.MaxValue && grid[x, y] == 1;
    }

    private async ValueTask MoveToDirectionAsync(Direction direction, bool withSkill)
    {
        var target = GetKickTarget(this.CurrentMap.Terrain.AIgrid, this.Position, direction, withSkill);
        if (target != this.Position)
        {
            await this.MoveAsync(target).ConfigureAwait(false);
        }
    }
}