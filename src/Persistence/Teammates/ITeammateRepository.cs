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
}
