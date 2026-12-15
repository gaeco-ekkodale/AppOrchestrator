// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Environments;
using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Module.Platform;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gaeco.AppOrchestrator.Module.Mfe;

public static class MfeModuleExtensions
{
    /// <summary>
    /// Registers the micro-frontend module.
    ///
    /// Reads its section eagerly so that a disabled module registers nothing at all - no hook,
    /// no listener, no HTTP client. That is what makes "off" mean off rather than "present but
    /// idle", and it is why the core has no <c>if (mfeEnabled)</c> anywhere: with no hook
    /// registered, the lifecycle dispatcher has nothing to run.
    ///
    /// Expects an <c>IDockerClient</c>, an <c>INetworkRepository</c> and an <c>IStackRepository</c>
    /// to be registered by the host: reading container labels needs the daemon, deciding which
    /// networks are ours to sync needs the registered environments, and the package of an MFE
    /// comes from its stack. The module owns none of them.
    /// </summary>
    public static IServiceCollection AddMfeModule(
        this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(MfeOptions.SectionName);
        var options = section.Get<MfeOptions>() ?? new MfeOptions();

        if (!options.Enabled)
            return services;

        services.Configure<MfeOptions>(section);
        services.AddPlatformHostAccess(configuration);

        // Named rather than typed: the sync service talks to a different host per network, all
        // discovered at runtime from container labels, so there is no base address to configure.
        services.AddHttpClient(MfeHttpClientName);

        services.TryAddSingleton<IEnvironmentNotices, EnvironmentNotices>();
        services.AddSingleton<IMfeSyncService, MfeSyncService>();
        services.AddSingleton<IStackLifecycleHook, MfeStackLifecycleHook>();

        if (options.EventListenerEnabled)
            services.AddHostedService<MfeDockerEventListener>();

        if (options.PendingSyncRetrySeconds > 0)
            services.AddHostedService<MfeSyncRetryService>();

        return services;
    }

    internal const string MfeHttpClientName = "MfeHostClient";
}
