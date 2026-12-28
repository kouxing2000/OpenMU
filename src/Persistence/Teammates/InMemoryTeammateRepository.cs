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
    private readonly ConcurrentDictionary<long, TeammateMemoryEntry> _memory = new();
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
        => ValueTask.FromResult<IReadOnlyList<TeammateMemoryEntry>>(this._memory.Values
            .Where(entry => profileIds.Contains(entry.ProfileId))
            .OrderBy(entry => entry.At)
            .ThenBy(entry => entry.Id)
            .ToList());

    /// <inheritdoc />
    public ValueTask AddMemoryAsync(TeammateMemoryEntry entry, CancellationToken cancellationToken = default)
    {
        entry.Id = Interlocked.Increment(ref this._lastId);
        this._memory[entry.Id] = entry;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TeammateMemorySummary>> GetMemorySummariesAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<TeammateMemorySummary>>(this._memory.Values
            .GroupBy(entry => entry.ProfileId)
            .Select(entries => new TeammateMemorySummary(
                entries.Key,
                entries.Count(),
                entries.Max(entry => entry.Kind is TeammateMemoryKind.FriendSaid or TeammateMemoryKind.TeammateSaid ? entry.At : (DateTime?)null)))
            .ToList());

    /// <inheritdoc />
    public async ValueTask AddAsync(IReadOnlyCollection<TeammateProfile> profiles, IReadOnlyCollection<TeammateMemoryEntry> memory, CancellationToken cancellationToken = default)
    {
        foreach (var profile in profiles)
        {
            await this.SaveProfileAsync(profile, cancellationToken).ConfigureAwait(false);
        }

        foreach (var entry in memory)
        {
            await this.AddMemoryAsync(entry, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask DeleteProfilesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
    {
        foreach (var profileId in profileIds)
        {
            this._profiles.TryRemove(profileId, out _);
        }

        foreach (var entry in this._memory.Values.Where(entry => profileIds.Contains(entry.ProfileId)))
        {
            this._memory.TryRemove(entry.Id, out _);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteMemoryAsync(long entryId, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(this._memory.TryRemove(entryId, out _));
}
