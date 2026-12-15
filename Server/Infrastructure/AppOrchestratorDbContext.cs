// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;
using Gaeco.AppOrchestrator.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Gaeco.AppOrchestrator.Infrastructure;

/// <summary>
/// Entity Framework Core context for AppOrchestrator persistence.
/// Defines registry, stack, and container-registry entity sets and relationships.
/// </summary>
public class AppOrchestratorDbContext : DbContext
{
    private static readonly ValueConverter<Dictionary<string, string>, string> JsonDictionary = new(
        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
        v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null) ?? new());

    private static readonly ValueComparer<Dictionary<string, string>> DictionaryComparer = new(
        (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
        v => v.Aggregate(0, (hash, pair) => HashCode.Combine(hash, pair.Key, pair.Value)),
        v => new Dictionary<string, string>(v));

    /// <summary>
    /// DbSet for application registries.
    /// </summary>
    public DbSet<AppRegistry> AppRegistries { get; set; }

    /// <summary>
    /// DbSet for deployed stacks (base type – includes both RegistryStack and CustomStack via TPH).
    /// </summary>
    public DbSet<Stack> Stacks { get; set; }

    /// <summary>
    /// Convenience DbSet for registry-managed stacks.
    /// </summary>
    public DbSet<RegistryStack> RegistryStacks { get; set; }

    /// <summary>
    /// Convenience DbSet for custom-compose stacks.
    /// </summary>
    public DbSet<CustomStack> CustomStacks { get; set; }

    /// <summary>
    /// DbSet for container registries.
    /// </summary>
    public DbSet<ContainerRegistry> ContainerRegistries { get; set; }

    /// <summary>
    /// DbSet for Docker networks.
    /// </summary>
    public DbSet<Network> Networks { get; set; }

    public DbSet<StackRevision> StackRevisions { get; set; }

    public DbSet<OperationRecord> OperationRecords { get; set; }

    public DbSet<OpenDeployment> OpenDeployments { get; set; }

    public DbSet<Project> Projects { get; set; }

    public DbSet<BlueprintRun> BlueprintRuns { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="AppOrchestratorDbContext"/> class.
    /// </summary>
    /// <param name="options">The options to be used by the DbContext.</param>
    public AppOrchestratorDbContext(DbContextOptions<AppOrchestratorDbContext> options) : base(options)
    {
    }

    /// <summary>
    /// Configures the entity relationships and database schema.
    /// Sets up keys and foreign-key relationships.
    /// </summary>
    /// <param name="modelBuilder">The builder being used to construct the model for the context.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Define primary keys.
        modelBuilder.Entity<AppRegistry>()
            .HasKey(r => new { r.Id });

        modelBuilder.Entity<AppRegistry>()
            .HasIndex(r => r.BaseUrl)
            .IsUnique();

        modelBuilder.Entity<Stack>()
            .HasKey(s => new { s.Id });

        modelBuilder.Entity<Stack>()
            .HasIndex(s => s.DockerProjectName)
            .IsUnique();

        // TPH discriminator for Stack hierarchy.
        modelBuilder.Entity<Stack>()
            .HasDiscriminator<string>("StackType")
            .HasValue<RegistryStack>("Registry")
            .HasValue<CustomStack>("Custom");

        modelBuilder.Entity<ContainerRegistry>()
            .HasKey(c => new { c.Id });

        modelBuilder.Entity<ContainerRegistry>()
            .HasIndex(c => c.ServerAddress)
            .IsUnique();

        modelBuilder.Entity<Network>()
            .HasKey(n => n.Name);

        modelBuilder.Entity<Network>()
            .Property(n => n.BackupInterval).HasConversion<string>().HasMaxLength(20);

        // Network owns a collection of shared EnvironmentVariables (stored in a separate table).
        // Composite PK ensures variable names are unique per network.
        modelBuilder.Entity<Network>()
            .OwnsMany(n => n.EnvironmentVariables, ev =>
            {
                ev.WithOwner().HasForeignKey("NetworkName");
                ev.HasKey("NetworkName", nameof(EnvironmentVariable.Name));
                ev.Property(e => e.Name).HasMaxLength(100).IsRequired();
                ev.Property(e => e.Value).HasMaxLength(4000).IsRequired();
            });

        // Network owns a collection of AllowedVersionSuffixes for update-channel filtering.
        modelBuilder.Entity<Network>()
            .OwnsMany(n => n.AllowedVersionSuffixes, s =>
            {
                s.WithOwner().HasForeignKey("NetworkName");
                s.HasKey("NetworkName", nameof(AllowedVersionSuffix.Suffix));
                s.Property(e => e.Suffix).HasMaxLength(100).IsRequired();
            });

        // Network to Stacks relationship (1:N).
        modelBuilder.Entity<Network>()
            .HasMany(n => n.Stacks)
            .WithOne(s => s.Network!)
            .HasForeignKey(s => s.NetworkName)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        // AppRegistry to RegistryStacks relationship.
        modelBuilder.Entity<AppRegistry>()
            .HasMany(e => e.Stacks)
            .WithOne(e => e.AppRegistry!)
            .HasForeignKey(e => e.AppRegistryId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<StackRevision>(revision =>
        {
            revision.HasIndex(r => new { r.StackId, r.Number }).IsUnique();

            revision.HasOne<Stack>()
                .WithMany()
                .HasForeignKey(r => r.StackId)
                .OnDelete(DeleteBehavior.Cascade);

            revision.Property(r => r.Reason).HasConversion<string>().HasMaxLength(50);

            revision.Property(r => r.Values).HasColumnType("jsonb").HasConversion(JsonDictionary, DictionaryComparer);
            revision.Property(r => r.Secrets).HasColumnType("jsonb").HasConversion(JsonDictionary, DictionaryComparer);
        });

        modelBuilder.Entity<Stack>()
            .HasOne<Project>()
            .WithMany()
            .HasForeignKey(s => s.BlueprintProject)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<BlueprintRun>(run =>
        {
            run.HasIndex(r => new { r.ProjectName, r.StartedAt });
            run.Property(r => r.Items).HasColumnType("jsonb");
        });

        // No foreign key to the stack: the history of a stack stays readable after it is deleted.
        modelBuilder.Entity<OperationRecord>(record =>
        {
            record.HasIndex(r => new { r.ProjectName, r.EnqueuedAt });
            record.HasIndex(r => r.State);
        });

        modelBuilder.Entity<OpenDeployment>(deployment =>
        {
            deployment.HasKey(d => new { d.DeploymentId, d.ProjectName });
            deployment.HasIndex(d => d.OperationId);
        });

        base.OnModelCreating(modelBuilder);
    }
}