// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Infrastructure.Repositories;
using Shouldly;

namespace Gaeco.AppOrchestrator.Infrastructure.Tests.Repositories;

public class ContainerRegistryRepositoryTests
{
    [Fact]
    public async Task AddAsync_PersistsRegistry()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new ContainerRegistryRepository(db);

        var registry = new ContainerRegistry { Name = "ACR", ServerAddress = "myregistry.azurecr.io" };
        await sut.AddAsync(registry, CancellationToken.None);

        var stored = await db.ContainerRegistries.FindAsync([registry.Id], TestContext.Current.CancellationToken);
        stored.ShouldNotBeNull();
        stored!.ServerAddress.ShouldBe("myregistry.azurecr.io");
    }

    [Fact]
    public async Task GetByServerAddressAsync_ReturnsRegistry_WhenExisting()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var registry = new ContainerRegistry { Name = "ACR", ServerAddress = "myregistry.azurecr.io" };
        db.ContainerRegistries.Add(registry);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var sut = new ContainerRegistryRepository(db);

        var result = await sut.GetByServerAddressAsync("myregistry.azurecr.io", CancellationToken.None);

        result.ShouldNotBeNull();
        result!.Name.ShouldBe("ACR");
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNull_WhenMissing()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new ContainerRegistryRepository(db);

        var result = await sut.GetByIdAsync(Guid.NewGuid(), CancellationToken.None);

        result.ShouldBeNull();
    }

    [Fact]
    public async Task ListAsync_ReturnsAllRegistries()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        db.ContainerRegistries.AddRange(
            new ContainerRegistry { Name = "ACR", ServerAddress = "myregistry.azurecr.io" },
            new ContainerRegistry { Name = "GHCR", ServerAddress = "ghcr.io" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var sut = new ContainerRegistryRepository(db);

        var result = await sut.ListAsync(CancellationToken.None);

        result.Count().ShouldBe(2);
        result.ShouldContain(x => x.ServerAddress == "ghcr.io");
    }

    [Fact]
    public async Task DeleteAsync_ReturnsFalse_WhenRegistryMissing()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new ContainerRegistryRepository(db);

        var deleted = await sut.DeleteAsync(Guid.NewGuid(), CancellationToken.None);

        deleted.ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteAsync_ReturnsTrue_AndRemovesRegistry_WhenExisting()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var registry = new ContainerRegistry { Name = "ACR", ServerAddress = "myregistry.azurecr.io" };
        db.ContainerRegistries.Add(registry);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var sut = new ContainerRegistryRepository(db);

        var deleted = await sut.DeleteAsync(registry.Id, CancellationToken.None);

        deleted.ShouldBeTrue();
        var stored = await db.ContainerRegistries.FindAsync([registry.Id], TestContext.Current.CancellationToken);
        stored.ShouldBeNull();
    }

    [Fact]
    public async Task UpdateAsync_PersistsChanges()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var registry = new ContainerRegistry { Name = "ACR", ServerAddress = "myregistry.azurecr.io" };
        db.ContainerRegistries.Add(registry);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var sut = new ContainerRegistryRepository(db);
        registry.Name = "ACR-Prod";
        registry.ServerAddress = "prod.azurecr.io";

        await sut.UpdateAsync(registry, CancellationToken.None);

        var stored = await db.ContainerRegistries.FindAsync([registry.Id], TestContext.Current.CancellationToken);
        stored.ShouldNotBeNull();
        stored!.Name.ShouldBe("ACR-Prod");
        stored.ServerAddress.ShouldBe("prod.azurecr.io");
    }
}
