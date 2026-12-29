// <copyright file="InterruptionGuard.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using System.Threading;

/// <summary>
/// Limits how often the hits of others may interrupt a player.
/// </summary>
/// <remarks>
/// The game client doesn't accept any input while its character gets pushed or shows the pain animation, which
/// takes more than half a second. A new push starts this time over. Without a limit, an attacker which pushes
/// with every hit, e.g. with the lightning skill, takes away the control over the character completely.
/// </remarks>
internal sealed class InterruptionGuard
{
    /// <summary>
    /// The minimum time between two interruptions.
    /// </summary>
    internal static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _timeProvider;

    private long _nextInterruption = long.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="InterruptionGuard"/> class.
    /// </summary>
    /// <param name="timeProvider">The time provider.</param>
    public InterruptionGuard(TimeProvider? timeProvider = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Tries to interrupt the player. When it succeeds, the next interruption is only possible after the
    /// <see cref="MinimumInterval"/>. Several attackers may call it at the same time, just one of them succeeds.
    /// </summary>
    /// <returns><c>true</c>, if the player may be interrupted now; otherwise, <c>false</c>.</returns>
    public bool TryInterrupt()
    {
        var now = this._timeProvider.GetTimestamp();
        var next = Volatile.Read(ref this._nextInterruption);
        var interval = (long)(MinimumInterval.TotalSeconds * this._timeProvider.TimestampFrequency);
        return now >= next
            && Interlocked.CompareExchange(ref this._nextInterruption, now + interval, next) == next;
    }
}
