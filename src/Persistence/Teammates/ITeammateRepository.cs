// <copyright file="ITeammateRepository.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.Teammates;

using System.Threading;

/// <summary>
/// Stores what the teammates remember.
/// </summary>
public interface ITeammateRepository
{
    /// <summary>
    /// Gets all profiles, also the inactive ones.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The profiles.</returns>
    ValueTask<IReadOnlyList<TeammateProfile>> GetProfilesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the profile, or updates it when it's already stored.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask SaveProfileAsync(TeammateProfile profile, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets everything which belongs to one of the profiles, the oldest first.
    /// </summary>
    /// <param name="profileIds">The identifiers of the profiles.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The memory.</returns>
    ValueTask<IReadOnlyList<TeammateMemoryEntry>> GetMemoryAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds an entry to the memory.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask AddMemoryAsync(TeammateMemoryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets how much is remembered for each profile. A profile without any memory is left out.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The summaries.</returns>
    ValueTask<IReadOnlyList<TeammateMemorySummary>> GetMemorySummariesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds new profiles and entries of the memory. Either everything is added, or nothing.
    /// </summary>
    /// <param name="profiles">The new profiles.</param>
    /// <param name="memory">The new entries, which can also belong to profiles which are already stored.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask AddAsync(IReadOnlyCollection<TeammateProfile> profiles, IReadOnlyCollection<TeammateMemoryEntry> memory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes profiles, together with everything which is remembered for them.
    /// </summary>
    /// <param name="profileIds">The identifiers of the profiles.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask DeleteProfilesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an entry of the memory.
    /// </summary>
    /// <param name="entryId">The identifier of the entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if there was such an entry.</returns>
    ValueTask<bool> DeleteMemoryAsync(long entryId, CancellationToken cancellationToken = default);
}
