// <copyright file="InterruptionGuardTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using System.Threading.Tasks;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;

/// <summary>
/// Tests for the <see cref="InterruptionGuard"/> and its use for the pushes and hit shocks of a player.
/// </summary>
[TestFixture]
public class InterruptionGuardTest
{
    /// <summary>
    /// After an interruption, the next one is only possible after the minimum interval.
    /// </summary>
    [Test]
    public void InterruptsOnlyOncePerInterval()
    {
        var clock = new ManualClock();
        var guard = new InterruptionGuard(clock);

        Assert.That(guard.TryInterrupt(), Is.True);
        Assert.That(guard.TryInterrupt(), Is.False);

        clock.Advance(InterruptionGuard.MinimumInterval - TimeSpan.FromMilliseconds(1));
        Assert.That(guard.TryInterrupt(), Is.False);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.That(guard.TryInterrupt(), Is.True);
        Assert.That(guard.TryInterrupt(), Is.False);
    }

    /// <summary>
    /// A refused interruption doesn't extend the protection. Otherwise, a fast attacker could never interrupt again.
    /// </summary>
    [Test]
    public void RefusedInterruptionDoesNotExtendTheInterval()
    {
        var clock = new ManualClock();
        var guard = new InterruptionGuard(clock);
        var interruptions = 0;

        // An attacker which hits twice per second for a minute.
        for (var hit = 0; hit < 120; hit++)
        {
            interruptions += guard.TryInterrupt() ? 1 : 0;
            clock.Advance(TimeSpan.FromMilliseconds(500));
        }

        Assert.That(interruptions, Is.EqualTo(20));
    }

    /// <summary>
    /// When several attackers hit at the same time, just one of them interrupts the player.
    /// </summary>
    [Test]
    public void JustOneOfSeveralAttackersInterrupts()
    {
        var guard = new InterruptionGuard(new ManualClock());
        var interruptions = 0;

        Parallel.For(0, 100, _ =>
        {
            if (guard.TryInterrupt())
            {
                Interlocked.Increment(ref interruptions);
            }
        });

        Assert.That(interruptions, Is.EqualTo(1));
    }

    /// <summary>
    /// A player which was hit-shocked is neither shocked nor pushed again by the next hits.
    /// </summary>
    [Test]
    public async Task ShockedPlayerIsNotInterruptedAgainAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        defender.Position = new(100, 100);
        defender.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.HitShockChance);
        var position = defender.Position;

        Assert.That(defender.GetHitInfo(100, DamageAttributes.Undefined, attacker).TriggersHitShock, Is.True);
        for (var hit = 0; hit < 50; hit++)
        {
            Assert.That(defender.GetHitInfo(100, DamageAttributes.Undefined, attacker).TriggersHitShock, Is.False);
            await defender.MoveRandomlyAsync().ConfigureAwait(false);
        }

        Assert.That(defender.Position, Is.EqualTo(position));
    }

    /// <summary>
    /// A push counts as an interruption, too: the hits after it don't shock the player.
    /// </summary>
    [Test]
    public async Task PushedPlayerIsNotShockedAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        defender.Position = new(100, 100);
        defender.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.HitShockChance);

        await defender.MoveRandomlyAsync().ConfigureAwait(false);

        Assert.That(defender.GetHitInfo(100, DamageAttributes.Undefined, attacker).TriggersHitShock, Is.False);
    }

    /// <summary>
    /// A hit which doesn't shock leaves the next interruption possible.
    /// </summary>
    [Test]
    public async Task HitWithoutShockDoesNotCountAsInterruptionAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        Assert.That(defender.GetHitInfo(100, DamageAttributes.Undefined, attacker).TriggersHitShock, Is.False);
        Assert.That(defender.TryInterrupt(), Is.True);
    }

    /// <summary>
    /// A clock which only advances when it's told to.
    /// </summary>
    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;

        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc />
        public override long GetTimestamp() => this._timestamp;

        /// <summary>
        /// Advances the clock.
        /// </summary>
        /// <param name="time">The time by which the clock advances.</param>
        public void Advance(TimeSpan time) => this._timestamp += time.Ticks;
    }
}
