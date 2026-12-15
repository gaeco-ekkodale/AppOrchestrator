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

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.ContainerRegistries;

internal static class ContainerRegistryTestData
{
    public static ContainerRegistry Create(string name = "ACR", string serverAddress = "myregistry.azurecr.io")
    {
        return new ContainerRegistry
        {
            Id = Guid.NewGuid(),
            Name = name,
            ServerAddress = serverAddress,
            CreatedAt = DateTime.UtcNow
        };
    }
}
