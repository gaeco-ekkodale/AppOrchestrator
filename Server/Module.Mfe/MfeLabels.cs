// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Module.Mfe;

/// <summary>
/// Docker label keys used for MFE plugins, app registration and host auto-discovery.
/// </summary>
internal static class MfeLabels
{
    /// <summary>The name of the identity the MFE belongs to; the host derives the plugin id from it.</summary>
    public const string Client = "app.client";
    public const string DisplayName = "app.mfe.displayName";
    public const string Description = "app.mfe.description";
    public const string IconPath = "app.mfe.iconPath";
    public const string EntrypointPath = "app.mfe.entrypointPath";
    public const string ExposedModule = "app.mfe.exposedModule";
    public const string Route = "app.mfe.route";

    public const string HostEnabled = Platform.PlatformHost.HostLabel;

    /// <summary>The labels the platform host reads; the orchestrator passes them on without reading them.</summary>
    public const string AppPrefix = "app.";

    public static bool IsAppLabel(string key) =>
        key.StartsWith(AppPrefix, StringComparison.Ordinal);
}
