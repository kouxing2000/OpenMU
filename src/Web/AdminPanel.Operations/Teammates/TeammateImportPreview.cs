// <copyright file="TeammateImportPreview.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

/// <summary>What is known about a file before the friend in it is imported.</summary>
/// <param name="Status">Whether it can be imported.</param>
/// <param name="Name">The name of the friend.</param>
/// <param name="ExportedAt">The time (UTC) at which the file was written.</param>
/// <param name="MemoryCount">The number of things the friend remembers.</param>
/// <param name="Characters">The names of the bot and of the character of the player, as they were called then.</param>
/// <param name="LoginName">The login name of the player with one of these characters; <c>null</c>, if there is none.</param>
public sealed record TeammateImportPreview(
    TeammateImportStatus Status,
    string Name = "",
    DateTime ExportedAt = default,
    int MemoryCount = 0,
    IReadOnlyList<(string TeammateName, string FriendName)>? Characters = null,
    string? LoginName = null);
