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

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

public static class StackPackage
{
    /// <summary>The package a stack was installed from; <c>null</c> for a custom stack.</summary>
    public static string? PackageIdOf(Stack stack) => (stack as RegistryStack)?.PackageId;
}
