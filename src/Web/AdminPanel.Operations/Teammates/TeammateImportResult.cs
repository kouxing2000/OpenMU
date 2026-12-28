// <copyright file="TeammateImportResult.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

/// <summary>The result of an import.</summary>
/// <param name="Status">Whether the friend was imported.</param>
/// <param name="ProfileId">The identifier of the friend.</param>
/// <param name="AddedCount">The number of things the friend remembers now, but didn't before.</param>
/// <param name="KnownCount">The number of things in the file which the friend still remembered.</param>
public sealed record TeammateImportResult(TeammateImportStatus Status, Guid ProfileId = default, int AddedCount = 0, int KnownCount = 0);
