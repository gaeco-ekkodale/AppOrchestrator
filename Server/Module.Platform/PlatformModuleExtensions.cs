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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gaeco.AppOrchestrator.Module.Platform;

/// <summary>Switches the platform registration on or off.</summary>
public sealed class PlatformRegistrationOptions
{
    public const string SectionName = "Modules:PlatformRegistration";

    /// <summary>Off by default: only an orchestrator that deploys onto a platform host needs it.</summary>
    public bool Enabled { get; set; }
}

public static class PlatformModuleExtensions
{
    /// <summary>
    /// Finding the platform host of an environment and calling it with its key. Shared by every
    /// module that talks to the host; registering it twice is harmless.
    /// </summary>
    public static IServiceCollection AddPlatformHostAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PlatformHostOptions>(configuration.GetSection(PlatformHostOptions.SectionName));
        services.AddHttpClient(PlatformHostClient.HttpClientName, client => client.Timeout = PlatformHostClient.Timeout);
        services.TryAddSingleton<IEnvironmentNotices, EnvironmentNotices>();
        services.TryAddSingleton<IPlatformHostLocator, PlatformHostLocator>();
        services.TryAddSingleton<IPlatformHostClient, PlatformHostClient>();
        return services;
    }

    /// <summary>
    /// Registers each package's services with the platform host of its environment before a
    /// deploy, and passes on what the host hands back. Disabled registers nothing.
    /// </summary>
    public static IServiceCollection AddPlatformRegistrationModule(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(PlatformRegistrationOptions.SectionName).Get<PlatformRegistrationOptions>()
            ?? new PlatformRegistrationOptions();

        if (!options.Enabled)
            return services;

        services.AddPlatformHostAccess(configuration);
        services.AddSingleton<IStackLifecycleHook, PlatformRegistrationHook>();
        return services;
    }
}
