// <copyright file="InMemoryTeammateRepository.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.Teammates;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>
/// An <see cref="ITeammateRepository"/> which forgets everything when the server stops. It's used when there is no
/// database, e.g. in the demo mode.
/// </summary>
public sealed class InMemoryTeammateRepository : ITeammateRepository
{
    private readonly ConcurrentDictionary<Guid, TeammateProfile> _profiles = new();
    private readonly ConcurrentQueue<TeammateMemoryEntry> _memory = new();
    private long _lastId;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TeammateProfile>> GetProfilesAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<TeammateProfile>>(this._profiles.Values.ToList());

    /// <inheritdoc />
    public ValueTask SaveProfileAsync(TeammateProfile profile, CancellationToken cancellationToken = default)
    {
        this._profiles[profile.Id] = profile;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TeammateMemoryEntry>> GetMemoryAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<TeammateMemoryEntry>>(this._memory.Where(entry => profileIds.Contains(entry.ProfileId)).ToList());

    /// <inheritdoc />
    public ValueTask AddMemoryAsync(TeammateMemoryEntry entry, CancellationToken cancellationToken = default)
    {
        entry.Id = Interlocked.Increment(ref this._lastId);
        this._memory.Enqueue(entry);
        return ValueTask.CompletedTask;
    }
}
