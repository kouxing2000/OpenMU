// <copyright file="TeammateMemorySummary.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// How much is remembered for a <see cref="TeammateProfile"/>.
/// </summary>
/// <param name="ProfileId">The identifier of the profile.</param>
/// <param name="Count">The number of entries.</param>
/// <param name="LastTalkAt">The time (UTC) at which one of the two said something the last time; <c>null</c>, if they never talked.</param>
public sealed record TeammateMemorySummary(Guid ProfileId, int Count, DateTime? LastTalkAt);
