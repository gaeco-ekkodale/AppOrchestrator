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

/// <summary>Docker container lifecycle state as represented in an <see cref="MfePayload"/>.</summary>
internal enum MfePluginState
{
    Running,
    Stopped
}

/// <summary>
/// Represents a single MFE plugin entry sent to the plugin host within an <see cref="MfeSnapshot"/>.
/// Built from Docker container labels (<c>app.mfe.*</c>).
/// </summary>
internal sealed class MfePayload
{
    /// <summary>
    /// Value of the <c>app.client</c> label, the Keycloak client id of the app the MFE belongs to;
    /// <c>null</c> when the label is missing. The host derives the plugin id from it.
    /// </summary>
    public string? Client { get; set; }

    /// <summary>
    /// Human-readable display name shown in the UI. Value of the <c>app.mfe.displayName</c> label; <c>null</c> when
    /// the label is missing, for instance for a viewer, which the host names by its own labels.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>Optional description. Value of the <c>app.mfe.description</c> label.</summary>
    public string? Description { get; set; }

    /// <summary>Base URL of the container hosting the plugin, derived from the Traefik router rule label.</summary>
    public required string ContainerBaseUrl { get; set; }

    /// <summary>Relative path to the plugin icon. Value of the <c>app.mfe.iconPath</c> label.</summary>
    public string? IconPath { get; set; }

    /// <summary>Relative path to the module federation entry point. Value of the <c>app.mfe.entrypointPath</c> label.</summary>
    public required string EntrypointPath { get; set; }

    /// <summary>Module name exposed by the plugin's module federation config. Value of the <c>app.mfe.exposedModule</c> label.</summary>
    public required string ExposedModule { get; set; }

    /// <summary>Frontend route under which the plugin is mounted. Value of the <c>app.mfe.route</c> label.</summary>
    public required string Route { get; set; }

    /// <summary>Whether the container is currently running or stopped.</summary>
    public MfePluginState State { get; set; } = MfePluginState.Running;
}



/// <summary>A container with <c>app.*</c> labels, MFE or not.</summary>
internal sealed class MfeContainerPayload
{
    /// <summary>The Compose service (<c>com.docker.compose.service</c>), else the container name.</summary>
    public required string Service { get; set; }

    /// <summary>
    /// The Compose project (<c>com.docker.compose.project</c>); <c>null</c> when the container was not started by Compose.
    /// The host binds each client to the project that declared it first.
    /// </summary>
    public string? Project { get; set; }

    /// <summary>All <c>app.*</c> labels of the container, unread.</summary>
    public required Dictionary<string, string> Labels { get; set; }
}

/// <summary>
/// Complete snapshot of a Docker network, sent to the plugin host on every sync call.
///
/// The host reconciles its local state from it:
/// <list type="bullet">
///   <item>Plugins absent from <see cref="Plugins"/> are removed (unregistered).</item>
///   <item>Plugins present but not yet known are created (registered).</item>
///   <item>The <c>app.*</c> labels of <see cref="Containers"/> complete what the host registered for them.</item>
/// </list>
/// </summary>
/// <param name="Plugins">All MFE containers in the network.</param>
/// <param name="Containers">All containers in the network with <c>app.*</c> labels, MFEs included.</param>
/// <param name="HostProject">
/// The Compose project of the host itself, which is not in <see cref="Containers"/>; <c>null</c> when it was not
/// started by Compose. The host binds its own client to it.
/// </param>
internal sealed record MfeSnapshot(
    IReadOnlyList<MfePayload> Plugins,
    IReadOnlyList<MfeContainerPayload> Containers,
    string? HostProject);
