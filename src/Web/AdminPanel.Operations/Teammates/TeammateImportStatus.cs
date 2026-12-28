// <copyright file="TeammateImportStatus.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

/// <summary>Tells whether a friend can be imported.</summary>
public enum TeammateImportStatus
{
    /// <summary>It can be imported, or was imported.</summary>
    Ok,

    /// <summary>The file doesn't contain a friend, or it's damaged.</summary>
    InvalidFile,

    /// <summary>The file was written by a newer version of the server.</summary>
    NewerVersion,

    /// <summary>There is no such account of a player.</summary>
    UnknownAccount,
}
