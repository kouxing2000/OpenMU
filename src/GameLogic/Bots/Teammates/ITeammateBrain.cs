// <copyright file="ITeammateBrain.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Threading;

/// <summary>
/// Reaches the brain of a teammate: a program of the player which asks a language model.
/// </summary>
/// <remarks>
/// The game never talks to a language model itself, so it neither knows which one it is nor has a key for it.
/// The contract is described in the Readme.md next to the implementation, in the project MUnique.OpenMU.TeammateBrain.
/// </remarks>
public interface ITeammateBrain
{
    /// <summary>
    /// Asks the brain what the teammate says and decides.
    /// </summary>
    /// <param name="address">The address of the brain.</param>
    /// <param name="instructions">Who the teammate is, the rules and the format of the answer, as text for a language model.</param>
    /// <param name="situation">What the teammate knows at the moment.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The answer of the brain, see <see cref="TeammateAnswer.Parse"/>.</returns>
    ValueTask<string> ThinkAsync(Uri address, string instructions, TeammateSituation situation, CancellationToken cancellationToken);

    /// <summary>
    /// Gets what the player wrote about an old friend, so that the teammate can be this friend.
    /// </summary>
    /// <param name="address">The address of the brain.</param>
    /// <param name="name">The name of the old friend.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The text; <c>null</c>, if the brain knows nobody with this name.</returns>
    ValueTask<string?> GetFriendAsync(Uri address, string name, CancellationToken cancellationToken);

    /// <summary>
    /// Checks if the brain can be reached, and if it is one.
    /// </summary>
    /// <param name="address">The address of the brain.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask CheckAsync(Uri address, CancellationToken cancellationToken);
}
