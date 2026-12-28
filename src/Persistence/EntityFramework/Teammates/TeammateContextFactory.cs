// <copyright file="TeammateContextFactory.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.EntityFramework.Teammates;

using Microsoft.EntityFrameworkCore.Design;

/// <summary>
/// Design-time factory for <see cref="TeammateContext"/>.
/// </summary>
public class TeammateContextFactory : IDesignTimeDbContextFactory<TeammateContext>
{
    /// <inheritdoc />
    public TeammateContext CreateDbContext(string[] args)
    {
        if (!ConnectionConfigurator.IsInitialized)
        {
            ConnectionConfigurator.Initialize(new ConfigFileDatabaseConnectionStringProvider());
        }

        return new TeammateContext();
    }
}
