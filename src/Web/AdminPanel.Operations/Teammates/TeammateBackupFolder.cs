// <copyright file="TeammateBackupFolder.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

using System.IO;
using System.Threading;

/// <summary>The folder in which a friend is saved before it's deleted.</summary>
/// <param name="path">The path of the folder. It's created when it's needed.</param>
public sealed class TeammateBackupFolder(string path)
{
    /// <summary>The name of the environment variable with the path of the folder.</summary>
    public const string SettingName = "TEAMMATE_BACKUP_PATH";

    /// <summary>Saves a file.</summary>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="content">The content.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The full path of the file.</returns>
    public async ValueTask<string> SaveAsync(string fileName, string content, CancellationToken cancellationToken)
    {
        var filePath = Path.Combine(Directory.CreateDirectory(path).FullName, Path.GetFileName(fileName));
        await File.WriteAllTextAsync(filePath, content, cancellationToken).ConfigureAwait(false);
        return filePath;
    }
}
