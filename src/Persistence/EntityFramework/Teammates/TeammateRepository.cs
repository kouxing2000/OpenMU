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
            .OrderBy(entry => entry.Id)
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
