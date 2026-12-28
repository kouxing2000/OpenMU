// <copyright file="TeammateMemoryPage.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

using MUnique.OpenMU.Persistence.Teammates;

/// <summary>A part of what a friend remembers.</summary>
/// <param name="Entries">The entries, the latest first.</param>
/// <param name="Total">The number of all entries which match the filter.</param>
public sealed record TeammateMemoryPage(IReadOnlyList<TeammateMemoryEntry> Entries, int Total);
