// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services.Backups;

namespace Gaeco.AppOrchestrator.Api.Tests;

internal static class BackupTestData
{
    public static BackupManifest Manifest(string project, BackupReason reason, string? version = "1.0.0", string? setId = null) => new()
    {
        Id = BackupStore.NewId(DateTime.UtcNow),
        CreatedAt = DateTime.UtcNow,
        Reason = reason,
        ProjectName = project,
        StackName = project,
        Kind = "Registry",
        PackageVersion = version,
        Data = [],
        ValuesSha256 = "",
        SecretNames = [],
        SharedVariableNames = [],
        NotBackedUp = [],
        SetId = setId
    };
}
