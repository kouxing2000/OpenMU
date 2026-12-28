// <copyright file="TeammateMemories.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using MUnique.OpenMU.Persistence.Teammates;
using Nito.AsyncEx;

/// <summary>
/// The memories of all teammates. A memory belongs to a person and not to a character: an old friend remembers the same
/// things, no matter which bot it is this time, and with which character of the account the player meets it. A bot which is
/// nobody else only has the memory of its own friendship.
/// </summary>
internal sealed class TeammateMemories
{
    private readonly ITeammateRepository _repository;
    private readonly Func<IEnumerable<TeammateProfile>> _getProfiles;
    private readonly Dictionary<string, TeammateMemory> _memories = new(StringComparer.Ordinal);
    private readonly AsyncLock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="TeammateMemories"/> class.
    /// </summary>
    /// <param name="repository">The repository of the memory.</param>
    /// <param name="getProfiles">Gets all profiles.</param>
    public TeammateMemories(ITeammateRepository repository, Func<IEnumerable<TeammateProfile>> getProfiles)
    {
        this._repository = repository;
        this._getProfiles = getProfiles;
    }

    /// <summary>
    /// Gets everything the person behind the profile remembers.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <returns>The memory.</returns>
    public async ValueTask<TeammateMemory> GetAsync(TeammateProfile profile)
    {
        using var l = await this._lock.LockAsync().ConfigureAwait(false);
        var person = profile.GetPersonKey();
        if (!this._memories.TryGetValue(person, out var memory))
        {
            var profiles = this._getProfiles().Where(other => other.GetPersonKey() == person).ToList();
            memory = new TeammateMemory(await this._repository.GetMemoryAsync(profiles.Select(other => other.Id).ToList()).ConfigureAwait(false), profiles);
            this._memories.Add(person, memory);
        }

        return memory;
    }

    /// <summary>
    /// Loads the memory again when it's needed the next time, because the person got another character.
    /// </summary>
    /// <param name="profile">The profile.</param>
    public async ValueTask RefreshAsync(TeammateProfile profile)
    {
        using var l = await this._lock.LockAsync().ConfigureAwait(false);
        this._memories.Remove(profile.GetPersonKey());
    }

    /// <summary>
    /// Loads all memories again when they are needed the next time, because somebody changed the stored ones.
    /// </summary>
    public async ValueTask RefreshAllAsync()
    {
        using var l = await this._lock.LockAsync().ConfigureAwait(false);
        this._memories.Clear();
    }
}
