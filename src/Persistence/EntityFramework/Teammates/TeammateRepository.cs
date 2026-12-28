// <copyright file="TeammateRepository.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.EntityFramework.Teammates;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using MUnique.OpenMU.Persistence.Teammates;
using Nito.AsyncEx;

/// <summary>
/// The <see cref="ITeammateRepository"/> which uses the database. It creates its tables when it's used the first time.
/// </summary>
public sealed class TeammateRepository : ITeammateRepository
{
    private readonly AsyncLock _migrationLock = new();
    private bool _isMigrated;

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TeammateProfile>> GetProfilesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Profiles.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask SaveProfileAsync(TeammateProfile profile, CancellationToken cancellationToken = default)
    {
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        var isStored = await context.Profiles.AnyAsync(stored => stored.Id == profile.Id, cancellationToken).ConfigureAwait(false);
        context.Entry(profile).State = isStored ? EntityState.Modified : EntityState.Added;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TeammateMemoryEntry>> GetMemoryAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
    {
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Memory
            .AsNoTracking()
            .Where(entry => profileIds.Contains(entry.ProfileId))
            .OrderBy(entry => entry.At)
            .ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AddMemoryAsync(TeammateMemoryEntry entry, CancellationToken cancellationToken = default)
    {
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        context.Memory.Add(entry);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TeammateMemorySummary>> GetMemorySummariesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Memory
            .GroupBy(entry => entry.ProfileId)
            .Select(entries => new TeammateMemorySummary(
                entries.Key,
                entries.Count(),
                entries.Max(entry => entry.Kind == TeammateMemoryKind.FriendSaid || entry.Kind == TeammateMemoryKind.TeammateSaid ? (DateTime?)entry.At : null)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AddAsync(IReadOnlyCollection<TeammateProfile> profiles, IReadOnlyCollection<TeammateMemoryEntry> memory, CancellationToken cancellationToken = default)
    {
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        context.Profiles.AddRange(profiles);
        context.Memory.AddRange(memory);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DeleteProfilesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
    {
        // The database deletes their memory with them.
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        await context.Profiles.Where(profile => profileIds.Contains(profile.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteMemoryAsync(long entryId, CancellationToken cancellationToken = default)
    {
        await using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Memory.Where(entry => entry.Id == entryId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private async ValueTask<TeammateContext> CreateContextAsync(CancellationToken cancellationToken)
    {
        if (!this._isMigrated)
        {
            using var l = await this._migrationLock.LockAsync(cancellationToken).ConfigureAwait(false);
            if (!this._isMigrated)
            {
                await using var context = new TeammateContext();
                await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
                this._isMigrated = true;
            }
        }

        return new TeammateContext();
    }
}
