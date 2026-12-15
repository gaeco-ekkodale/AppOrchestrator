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
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Services;
using Gaeco.AppOrchestrator.Api.Endpoints.Projects;
using Gaeco.AppOrchestrator.Api.Endpoints.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Blueprints;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Module.Mfe;
using Gaeco.AppOrchestrator.Module.Platform;
using Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Storage;
using Gaeco.AppOrchestrator.Infrastructure;
using Docker.DotNet;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Gaeco.AppOrchestrator.Api.Core.Extensions;

/// <summary>
/// Extension methods for configuring application services.
/// </summary>
public static class ServiceExtensions
{
    /// <summary>
    /// Configures and registers application services in the service collection.
    /// </summary>
    /// <param name="services">The service collection to configure</param>
    public static void ConfigureServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Data Protection for encrypting registry API keys.
        // Keys are persisted relative to the configured root path so they survive container restarts.
        var rootPath = configuration["Orchestrator:RootPath"] ?? "/orchestrator";
        var dpKeysPath = Path.Combine(rootPath, "dp-keys");
        services.AddDataProtection()
            .SetApplicationName("AppOrchestrator")
            .PersistKeysToFileSystem(new DirectoryInfo(dpKeysPath));

        services.AddSingleton<IRegistrySecretProtector, RegistrySecretProtector>();
        services.AddSingleton<IValueProtector, ValueProtector>();

        // Dependency injection for external services
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();

        // HTTP client used to communicate with AppRegistry microservices
        services.AddHttpClient("RegistryClient");

        // Docker client - communicates with the host Docker daemon.
        // The endpoint URI is read from Orchestrator:DockerHostUri (appsettings):
        //   Linux / Docker container : unix:///var/run/docker.sock
        //   Windows local dev        : npipe://./pipe/docker_engine
        services.AddSingleton<IDockerClient>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<OrchestratorOptions>>().Value;
            var endpoint = new Uri(opts.DockerHostUri);
            return new DockerClientConfiguration(endpoint).CreateClient();
        });

        // Application services
        services.AddScoped<IFileService, FileService>();
        services.AddScoped<IComposeEnvironmentBuilder, ComposeEnvironmentBuilder>();
        services.AddScoped<IDockerComposeCommandRunner, DockerComposeCommandRunner>();
        services.AddScoped<IComposeOperationExecutor, ComposeOperationExecutor>();

        // Function-group application services
        services.AddScoped<IStackDeploymentService, StackDeploymentService>();
        services.AddScoped<IDockerProjectService, DockerProjectService>();
        services.AddScoped<IDockerContainerService, DockerContainerService>();
        services.AddScoped<IDockerCliRunner, DockerCliRunner>();
        services.AddScoped<IDockerRegistryService, DockerRegistryService>();
        services.AddScoped<IDockerNetworkService, DockerNetworkService>();
        services.AddScoped<IAppRegistryClient, AppRegistryClient>();
        services.AddScoped<IRegistryProxyService, RegistryProxyService>();
        services.AddScoped<IStackBackupService, StackBackupService>();
        services.AddScoped<IStackValuesService, StackValuesService>();

        // Backups
        services.AddSingleton<BackupStore>();
        services.AddSingleton<ITarArchiver, TarArchiver>();
        services.AddScoped<IStackBackups, StackBackups>();
        services.AddScoped<IStackBackupWorkflow, StackBackupWorkflow>();
        services.AddScoped<IOperationHandler<BackupStackCommand>, BackupStackHandler>();
        services.AddScoped<IOperationHandler<RestoreStackBackupCommand>, RestoreStackBackupHandler>();
        services.AddScoped<IRestoreAsNew, RestoreAsNew>();
        services.AddScoped<BackupTransfer>();
        services.AddScoped<IOperationHandler<RestoreStackAsNewCommand>, RestoreStackAsNewHandler>();
        services.AddScoped<IOperationHandler<ExportStackBackupCommand>, ExportStackBackupHandler>();
        services.AddScoped<IEnvironmentBackups, EnvironmentBackups>();
        services.AddScoped<IOperationHandler<BackupEnvironmentCommand>, BackupEnvironmentHandler>();
        services.AddScoped<IOperationHandler<RestoreEnvironmentCommand>, RestoreEnvironmentHandler>();
        services.AddScoped<IOperationHandler<ExportEnvironmentBackupCommand>, ExportEnvironmentBackupHandler>();
        services.AddHostedService<BackupScheduler>();
        services.AddScoped<IValuesCompletenessCheck, ValuesCompletenessCheck>();
        services.AddScoped<IVersionRulesCheck, VersionRulesCheck>();
        services.AddScoped<IStackRenamer, StackRenamer>();
        services.AddScoped<IBlueprintPlanner, BlueprintPlanner>();
        services.AddScoped<IBlueprintRunner, BlueprintRunner>();
        services.AddScoped<IOperationHandler<ApplyBlueprintCommand>, ApplyBlueprintHandler>();
        services.AddScoped<IOperationHandler<RenameStackCommand>, RenameStackHandler>();

        // Before the operation worker: no stack may start before its values are in the database.
        services.AddHostedService<LegacyEnvFileMigration>();

        // Background operations: queue, in-memory tracking, and the worker that drains it.
        // The registry is a singleton because it is the process-wide claim on "one operation
        // per stack"; per-scope instances would each admit their own.
        services.AddSingleton<IOperationRegistry, OperationRegistry>();
        services.AddSingleton<IOperationQueue, OperationQueue>();
        services.AddSingleton<IOperationEventBus, OperationEventBus>();
        services.AddSingleton<IStreamTicketStore, StreamTicketStore>();
        services.AddScoped<IOperationLauncher, OperationLauncher>();
        services.AddScoped<ICurrentActor, CurrentActor>();
        services.AddScoped<ICurrentOperation, CurrentOperation>();

        // Stored history of every operation. Started before the worker and stopped after it,
        // so the worker's last changes are still written.
        services.AddSingleton<OperationJournal>();
        services.AddSingleton<IOperationJournal>(sp => sp.GetRequiredService<OperationJournal>());
        services.AddHostedService(sp => sp.GetRequiredService<OperationJournal>());

        // Before the worker: a stack an earlier process left half done must be locked before
        // anything new can start on it.
        services.AddHostedService<OperationRecovery>();
        services.AddHostedService<OperationWorker>();

        services.AddSingleton<IEnvironmentNotices, EnvironmentNotices>();
        services.AddSingleton<ISystemWarnings, SystemWarnings>();
        services.AddHostedService<DockerEngineCheck>();
        services.AddMfeModule(configuration);
        services.AddPlatformRegistrationModule(configuration);

        // Reports what Docker does on its own - a healthcheck going green, a container
        // exiting, someone using the CLI - none of which is an operation.
        services.AddHostedService<StackStateEventListener>();

        // Operation handlers run inside the worker's scope, so they may use scoped services.
        services.AddScoped<IOperationHandler<RedeployStackCommand>, RedeployStackHandler>();
        services.AddScoped<IOperationHandler<StartStackCommand>, StartStackHandler>();
        services.AddScoped<IOperationHandler<StopStackCommand>, StopStackHandler>();
        services.AddScoped<IOperationHandler<RestartStackCommand>, RestartStackHandler>();
        services.AddScoped<IOperationHandler<ProvisionRegistryStackCommand>, ProvisionRegistryStackHandler>();
        services.AddScoped<IOperationHandler<ProvisionCustomStackCommand>, ProvisionCustomStackHandler>();
        services.AddScoped<IOperationHandler<UpdateStackCommandEnvelope>, UpdateStackHandler>();
        services.AddScoped<IOperationHandler<UpdateStackComposeCommandEnvelope>, UpdateStackComposeHandler>();
        services.AddScoped<IOperationHandler<DeleteStackCommand>, DeleteStackHandler>();
        services.AddScoped<IOperationHandler<DeleteStackVolumesCommand>, DeleteStackVolumesHandler>();
        services.AddScoped<IOperationHandler<RenewCredentialsCommand>, RenewCredentialsHandler>();
        services.AddScoped<IOperationHandler<ResumeDeploymentCommand>, ResumeDeploymentHandler>();

        // Runs whatever the modules registered, around a deploy and after a delete.
        services.AddScoped<StackLifecycleDispatcher>();
        services.AddScoped<DeploymentTransaction>();
    }
}