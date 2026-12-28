// <copyright file="TeammateContext.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Persistence.EntityFramework.Teammates;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// The context which holds the memory of the teammates.
/// </summary>
/// <remarks>
/// It uses an own schema and an own set of migrations, so it doesn't interfere with the migrations of the game data.
/// The connection is the one of the <see cref="EntityDataContext"/>, which is allowed to create the schema.
/// </remarks>
public class TeammateContext : DbContext
{
    /// <summary>
    /// Gets or sets the profiles.
    /// </summary>
    public DbSet<TeammateProfile> Profiles { get; set; } = null!;

    /// <summary>
    /// Gets or sets what they remember.
    /// </summary>
    public DbSet<TeammateMemoryEntry> Memory { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        // see https://github.com/dotnet/efcore/issues/34431
        optionsBuilder.ConfigureWarnings(a => a.Ignore(RelationalEventId.PendingModelChangesWarning));
        optionsBuilder.UseNpgsql(
            ConnectionConfigurator.GetConnectionString<EntityDataContext>(),
            options => options.MigrationsHistoryTable(HistoryRepository.DefaultTableName, SchemaNames.Teammate));
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(SchemaNames.Teammate);
        modelBuilder.Entity<TeammateProfile>(entity =>
        {
            entity.ToTable(nameof(TeammateProfile), SchemaNames.Teammate);
            entity.HasKey(profile => profile.Id);
            entity.Property(profile => profile.Id).ValueGeneratedNever();
            entity.HasIndex(profile => new { profile.FriendId, profile.TeammateId, profile.OldFriendName }).IsUnique();
        });

        modelBuilder.Entity<TeammateMemoryEntry>(entity =>
        {
            entity.ToTable(nameof(TeammateMemoryEntry), SchemaNames.Teammate);
            entity.HasKey(entry => entry.Id);
            entity.HasIndex(entry => new { entry.ProfileId, entry.Id });
            entity.HasOne<TeammateProfile>().WithMany().HasForeignKey(entry => entry.ProfileId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
