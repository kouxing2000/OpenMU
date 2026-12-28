// <copyright file="TeammateTalk.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// A player and the teammate in the game, and the way to its brain.
/// </summary>
/// <param name="Teammate">The teammate.</param>
/// <param name="Friend">The player.</param>
/// <param name="Configuration">The configuration.</param>
/// <param name="IsBrainAvailable">Determines whether the brain answered the last time.</param>
/// <param name="AskAsync">Asks the brain with the instructions and the situation; the result is <c>null</c>, if it didn't answer.</param>
internal sealed record TeammateTalk(
    OfflinePlayer Teammate,
    Player Friend,
    AiTeammateConfiguration Configuration,
    Func<bool> IsBrainAvailable,
    Func<string, TeammateSituation, ValueTask<string?>> AskAsync);
