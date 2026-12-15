// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Operations;

/// <summary>Builders for operation DTOs used across endpoint tests.</summary>
internal static class OperationTestData
{
    public static OperationDTO Queued(OperationKind kind, string projectName) => new()
    {
        Id = Guid.NewGuid(),
        Kind = kind,
        State = OperationState.Queued,
        ProjectName = projectName,
        EnqueuedAt = DateTime.UtcNow,
        ServerInstanceId = Guid.NewGuid()
    };
}
