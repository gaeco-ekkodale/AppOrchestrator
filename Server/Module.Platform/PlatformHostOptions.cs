// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Module.Platform;

/// <summary>What goes to the platform host of an environment with a deployment.</summary>
public sealed class PlatformHostOptions
{
    public const string SectionName = "Modules:PlatformHost";

    /// <summary>
    /// The folder of the package files whose files go to the platform host with the prepare of a deployment,
    /// relative to the unpacked package files; its subfolders included.
    /// </summary>
    public string FilesFolder { get; set; } = "gaeco";
}
