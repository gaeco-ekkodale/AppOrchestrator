// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;
using System.Text.RegularExpressions;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using YamlDotNet.RepresentationModel;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>What happens to a running stack while it is backed up.</summary>
public enum StopMode
{
    /// <summary>Stopped for the copy and started again afterwards.</summary>
    StopAndRestart,

    /// <summary>Stopped for the copy and left stopped, because the caller replaces it next.</summary>
    StopAndLeaveStopped,

    /// <summary>The caller has already stopped it, together with others that must match.</summary>
    AlreadyStopped
}

/// <summary>Takes and puts back the backup of one stack. Locking and compose runs are the caller's.</summary>
public interface IStackBackups
{
    Task<BackupManifest> CaptureAsync(Stack stack, BackupReason reason, StopMode stopMode, string? setId = null, CancellationToken ct = default);

    /// <summary>
    /// Puts a backup back into the workspace of <paramref name="stack"/>, which must be stopped.
    /// Does not start it. <paramref name="secrets"/> are added to the backup's values in full
    /// mode; secrets not given keep what the stack has.
    /// </summary>
    Task RestoreInPlaceAsync(
        Stack stack, BackupManifest manifest, RestoreMode mode,
        IReadOnlyDictionary<string, string>? secrets = null, CancellationToken ct = default);

    /// <summary>Checks that every file of the backup is complete and unchanged.</summary>
    Task VerifyAsync(BackupManifest manifest, CancellationToken ct = default);
}

/// <inheritdoc cref="IStackBackups"/>
public partial class StackBackups(
    BackupStore store,
    ITarArchiver tar,
    IFileService fileService,
    IStackValuesService stackValues,
    IStackRepository stackRepository,
    IDockerProjectService docker,
    ICurrentActor actor,
    ILogger<StackBackups> logger)
    : IStackBackups
{
    /// <summary>Name of the data entry that holds files lying directly under <c>volumes/</c>.</summary>
    public const string TopLevelFiles = "_top-level";

    public async Task<BackupManifest> CaptureAsync(
        Stack stack, BackupReason reason, StopMode stopMode, string? setId = null, CancellationToken ct = default)
    {
        var project = stack.DockerProjectName;
        var workspace = fileService.GetInternalWorkspacePath(project);
        var volumes = Path.Combine(workspace, BackupStore.VolumesFolder);

        EnsureSpace(store.Root, DirectorySize(volumes));

        var id = BackupStore.NewId(DateTime.UtcNow);
        var partial = store.BeginWrite(project, id);

        try
        {
            var wasRunning = stopMode != StopMode.AlreadyStopped &&
                             (await docker.GetAllProjectStatesAsync(ct)).For(project).RunningCount > 0;
            if (wasRunning)
                await docker.StopProjectAsync(project, ct);

            List<BackupDataEntry> data;
            try
            {
                CopyWorkspaceWithoutData(workspace, Path.Combine(partial, BackupStore.WorkspaceFolder));
                data = await PackDataAsync(volumes, Path.Combine(partial, BackupStore.WorkspaceFolder, BackupStore.VolumesFolder), ct);
            }
            finally
            {
                // Not cancellable: a stack the user had running must not stay down because the
                // backup was aborted.
                if (wasRunning && stopMode == StopMode.StopAndRestart)
                    await docker.StartProjectAsync(project, CancellationToken.None);
            }

            var view = await stackValues.GetViewAsync(stack, ct);
            var valuesPath = Path.Combine(partial, BackupStore.ValuesFile);
            await File.WriteAllTextAsync(valuesPath, JsonSerializer.Serialize(view.Values, BackupStore.Json), ct);

            var compose = await fileService.ReadComposeFileAsync(workspace, ct);
            var schema = await fileService.ReadEnvSchemaAsync(workspace, ct);
            var revision = (await stackValues.ListAsync(stack, ct)).FirstOrDefault();

            var manifest = new BackupManifest
            {
                Id = id,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actor.Name,
                Reason = reason,
                ProjectName = project,
                StackName = stack.StackName,
                Kind = stack is RegistryStack ? "Registry" : "Custom",
                NetworkName = stack.NetworkName,
                RegistryUrl = (stack as RegistryStack)?.AppRegistry?.BaseUrl,
                PackageId = (stack as RegistryStack)?.PackageId,
                PackageVersion = (stack as RegistryStack)?.PackageVersion,
                RevisionNumber = revision?.Number,
                Data = data,
                ValuesSha256 = await BackupStore.Sha256Async(valuesPath, ct),
                SecretNames = view.SecretsSet,
                SharedVariableNames = UsedSharedVariables(stack.Network, compose, schema.Select(f => f.Name)),
                NotBackedUp = MountsOutsideVolumes(compose),
                SetId = setId
            };

            await store.CommitAsync(partial, manifest, ct);
            logger.LogInformation("Backed up {Project} as {Id} ({Reason}, {Count} data folders).",
                project, id, reason, data.Count);
            return manifest;
        }
        catch
        {
            store.Abort(partial);
            throw;
        }
    }

    public async Task VerifyAsync(BackupManifest manifest, CancellationToken ct = default)
    {
        var directory = store.BackupDirectory(manifest.ProjectName, manifest.Id);

        if (await BackupStore.Sha256Async(Path.Combine(directory, BackupStore.ValuesFile), ct) != manifest.ValuesSha256)
            throw new InvalidDataException($"Backup {manifest.Id} is damaged: its values do not match their checksum.");

        foreach (var entry in manifest.Data)
        {
            var tarPath = DataPath(directory, entry.Name);
            if (!File.Exists(tarPath) || await BackupStore.Sha256Async(tarPath, ct) != entry.Sha256)
                throw new InvalidDataException($"Backup {manifest.Id} is damaged: data folder '{entry.Name}' does not match its checksum.");

            await TarArchiver.EnsureContainedAsync(tarPath, ct);
        }
    }

    public async Task RestoreInPlaceAsync(
        Stack stack, BackupManifest manifest, RestoreMode mode,
        IReadOnlyDictionary<string, string>? secrets = null, CancellationToken ct = default)
    {
        await VerifyAsync(manifest, ct);

        var source = Path.Combine(store.BackupDirectory(manifest.ProjectName, manifest.Id), BackupStore.WorkspaceFolder);
        var workspace = fileService.GetInternalWorkspacePath(stack.DockerProjectName);
        var volumes = Path.Combine(workspace, BackupStore.VolumesFolder);
        Directory.CreateDirectory(workspace);

        if (mode == RestoreMode.Full)
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(workspace))
            {
                if (Path.GetFileName(entry) == BackupStore.VolumesFolder) continue;
                if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true);
                else File.Delete(entry);
            }

            CopyWorkspaceWithoutData(source, workspace);
        }

        // The data folder is emptied first: whatever the stack wrote after the backup must not
        // survive next to the restored files.
        if (Directory.Exists(volumes))
            Directory.Delete(volumes, recursive: true);
        Directory.CreateDirectory(volumes);

        foreach (var entry in manifest.Data)
        {
            var target = entry.Name == TopLevelFiles ? volumes : Path.Combine(volumes, entry.Name);
            Directory.CreateDirectory(target);
            await tar.ExtractAsync(DataPath(Path.GetDirectoryName(source)!, entry.Name), target, ct);
        }

        if (mode == RestoreMode.Full)
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(
                await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(source)!, BackupStore.ValuesFile), ct),
                BackupStore.Json) ?? [];

            foreach (var (name, value) in secrets ?? new Dictionary<string, string>())
                values[name] = value;

            if (stack is RegistryStack registryStack && manifest.PackageVersion is { } version)
            {
                registryStack.PackageVersion = version;
                await stackRepository.UpdateAsync(stack, ct);
            }

            // Secrets are not in the backup; restored in place, the stack keeps the ones it has.
            await stackValues.RecordAsync(stack, StackRevisionReason.Restored, values, manifest.PackageVersion, ct);
        }

        logger.LogInformation("Restored backup {Id} into {Project} ({Mode}).", manifest.Id, stack.DockerProjectName, mode);
    }

    private async Task<List<BackupDataEntry>> PackDataAsync(string volumes, string target, CancellationToken ct)
    {
        var entries = new List<BackupDataEntry>();
        if (!Directory.Exists(volumes)) return entries;

        Directory.CreateDirectory(target);

        foreach (var folder in Directory.GetDirectories(volumes).Order(StringComparer.Ordinal))
            entries.Add(await PackAsync(Path.GetFileName(folder), folder, target, ct));

        if (Directory.GetFiles(volumes).Length > 0)
        {
            // Files lying directly under volumes/ go into one archive of their own.
            var staging = Path.Combine(Path.GetDirectoryName(target)!, ".top-level");
            Directory.CreateDirectory(staging);
            foreach (var file in Directory.GetFiles(volumes))
                File.Copy(file, Path.Combine(staging, Path.GetFileName(file)));
            entries.Add(await PackAsync(TopLevelFiles, staging, target, ct));
            Directory.Delete(staging, recursive: true);
        }

        return entries;
    }

    private async Task<BackupDataEntry> PackAsync(string name, string source, string target, CancellationToken ct)
    {
        var tarPath = Path.Combine(target, name + ".tar");
        await tar.CreateAsync(source, tarPath, ct);
        return new BackupDataEntry(name, new FileInfo(tarPath).Length, await BackupStore.Sha256Async(tarPath, ct));
    }

    private static string DataPath(string backupDirectory, string name)
        => Path.Combine(backupDirectory, BackupStore.WorkspaceFolder, BackupStore.VolumesFolder, name + ".tar");

    /// <summary>Copies a workspace without its data and without a leftover <c>.env</c>.</summary>
    private static void CopyWorkspaceWithoutData(string source, string target)
    {
        Directory.CreateDirectory(target);
        if (!Directory.Exists(source)) return;

        foreach (var file in Directory.GetFiles(source))
        {
            if (Path.GetFileName(file) == ".env") continue;
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            if (Path.GetFileName(directory) == BackupStore.VolumesFolder) continue;
            CopyTree(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }

    private static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        foreach (var directory in Directory.GetDirectories(source))
            CopyTree(directory, Path.Combine(target, Path.GetFileName(directory)));
    }

    private static long DirectorySize(string path)
        => Directory.Exists(path)
            ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
            : 0;

    private static void EnsureSpace(string root, long needed)
    {
        Directory.CreateDirectory(root);
        var available = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace;
        if (available < needed)
            throw new IOException(
                $"Not enough space for the backup: {needed / 1_048_576} MB needed, {available / 1_048_576} MB free under {root}.");
    }

    /// <summary>Shared variables of the environment that the compose file or env schema refers to.</summary>
    public static IReadOnlyList<string> UsedSharedVariables(Network? network, string compose, IEnumerable<string> schemaNames)
    {
        if (network is null) return [];

        var referenced = VariableReference().Matches(compose).Select(m => m.Groups[1].Value)
            .Concat(schemaNames)
            .ToHashSet(StringComparer.Ordinal);

        return network.EnvironmentVariables
            .Select(v => v.Name)
            .Where(referenced.Contains)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Mounts of the compose file whose data is not under <c>volumes/</c>: host paths outside
    /// the workspace and named Docker volumes. They are listed in the manifest, not backed up.
    /// </summary>
    public static IReadOnlyList<string> MountsOutsideVolumes(string compose)
    {
        var outside = new List<string>();
        if (string.IsNullOrWhiteSpace(compose)) return outside;

        YamlStream yaml = new();
        try
        {
            yaml.Load(new StringReader(compose));
        }
        catch (YamlDotNet.Core.YamlException)
        {
            return outside;
        }

        if (yaml.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root ||
            !root.Children.TryGetValue(new YamlScalarNode("services"), out var servicesNode) ||
            servicesNode is not YamlMappingNode services)
            return outside;

        foreach (var (serviceName, serviceNode) in services.Children)
        {
            if (serviceNode is not YamlMappingNode service ||
                !service.Children.TryGetValue(new YamlScalarNode("volumes"), out var volumesNode) ||
                volumesNode is not YamlSequenceNode mounts)
                continue;

            foreach (var mount in mounts)
            {
                var source = mount switch
                {
                    YamlScalarNode scalar => scalar.Value?.Split(':')[0],
                    YamlMappingNode map when map.Children.TryGetValue(new YamlScalarNode("source"), out var s) => (s as YamlScalarNode)?.Value,
                    _ => null
                };

                if (string.IsNullOrWhiteSpace(source) ||
                    source.StartsWith("${VOLUME_BASE_PATH", StringComparison.Ordinal) ||
                    source.StartsWith("${PACKAGE_FILES_DIR", StringComparison.Ordinal))
                    continue;

                outside.Add($"{serviceName}: {source}");
            }
        }

        return outside;
    }

    [GeneratedRegex(@"\$\{([A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex VariableReference();
}
