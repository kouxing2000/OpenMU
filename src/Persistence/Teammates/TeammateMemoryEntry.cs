// <copyright file="TeammateMemoryEntry.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// One thing which a teammate remembers. The entries are only added, never changed.
/// </summary>
public class TeammateMemoryEntry
{
    /// <summary>
    /// Gets or sets the identifier. It's assigned by the storage, in the order in which the entries are added.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the <see cref="TeammateProfile"/> to which it belongs.
    /// </summary>
    public Guid ProfileId { get; set; }

    /// <summary>
    /// Gets or sets the time (UTC).
    /// </summary>
    public DateTime At { get; set; }

    /// <summary>
    /// Gets or sets the kind.
    /// </summary>
    public TeammateMemoryKind Kind { get; set; }

    /// <summary>
    /// Gets or sets the text.
    /// </summary>
    public string Text { get; set; } = string.Empty;
}
