// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Cryptography;
using System.Text.Json;
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Microsoft.Extensions.Options;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>
/// Where backups live on disk, and the only thing that decides their paths.
///
/// <c>{BackupRoot}/{projectName}/{backupId}/</c> holds one backup: <c>manifest.json</c>,
/// <c>values.json</c> and <c>workspace/</c>. It sits outside the workspaces, so renaming or
/// deleting a stack does not take its backups with it. A backup is written into a directory
/// starting with a dot and only moved into place once its manifest is written; anything
/// still starting with a dot is unfinished.
/// </summary>
public class BackupStore(IOptions<OrchestratorOptions> options, ILogger<BackupStore> logger)
{
    public const string ManifestFile = "manifest.json";
    public const string ValuesFile = "values.json";
    public const string WorkspaceFolder = "workspace";
    public const string VolumesFolder = "volumes";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string Root => options.Value.BackupRoot ?? Path.Combine(options.Value.RootPath, "backups");

    public string StackDirectory(string projectName) => Path.Combine(Root, ProjectName.EnsureValid(projectName));

    public string BackupDirectory(string projectName, string backupId) =>
        Path.Combine(StackDirectory(projectName), EnsureValidId(backupId));

    /// <summary>A sortable id: the instant it was taken plus randomness, so two in one second cannot collide.</summary>
    public static string NewId(DateTime utcNow) =>
        $"{utcNow:yyyyMMdd'T'HHmmss'Z'}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3))}";

    /// <summary>Creates the hidden directory a new backup is written into.</summary>
    public string BeginWrite(string projectName, string backupId)
    {
        var partial = Path.Combine(StackDirectory(projectName), "." + EnsureValidId(backupId));
        if (Directory.Exists(partial))
            Directory.Delete(partial, recursive: true);
        Directory.CreateDirectory(partial);
        return partial;
    }

    /// <summary>Writes the manifest and moves the backup into place. Until here it does not exist.</summary>
    public async Task CommitAsync(string partialDirectory, BackupManifest manifest, CancellationToken ct)
    {
        await File.WriteAllTextAsync(
            Path.Combine(partialDirectory, ManifestFile), JsonSerializer.Serialize(manifest, Json), ct);

        Directory.Move(partialDirectory, BackupDirectory(manifest.ProjectName, manifest.Id));
    }

    public void Abort(string partialDirectory)
    {
        try
        {
            if (Directory.Exists(partialDirectory))
                Directory.Delete(partialDirectory, recursive: true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove the unfinished backup {Path}.", partialDirectory);
        }
    }

    /// <summary>Every finished backup of a stack, newest first.</summary>
    public async Task<List<BackupManifest>> ListAsync(string projectName, CancellationToken ct)
    {
        var directory = StackDirectory(projectName);
        if (!Directory.Exists(directory)) return [];

        var manifests = new List<BackupManifest>();
        foreach (var backup in Directory.GetDirectories(directory))
        {
            if (Path.GetFileName(backup).StartsWith('.')) continue;
            if (await TryReadAsync(backup, ct) is { } manifest)
                manifests.Add(manifest);
        }

        return manifests.OrderByDescending(m => m.Id, StringComparer.Ordinal).ToList();
    }

    public Task<BackupManifest?> GetAsync(string projectName, string backupId, CancellationToken ct)
        => TryReadAsync(BackupDirectory(projectName, backupId), ct);

    public void Delete(string projectName, string backupId)
    {
        var directory = BackupDirectory(projectName, backupId);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    /// <summary>
    /// Moves the backups of a renamed stack to its new name, and points every manifest and
    /// environment backup at it.
    /// </summary>
    public async Task MoveProjectAsync(string oldProjectName, string newProjectName, CancellationToken ct)
    {
        var oldDirectory = StackDirectory(oldProjectName);
        if (!Directory.Exists(oldDirectory)) return;

        var newDirectory = StackDirectory(newProjectName);
        Directory.Move(oldDirectory, newDirectory);

        foreach (var manifest in await ListAsync(newProjectName, ct))
        {
            await File.WriteAllTextAsync(
                Path.Combine(BackupDirectory(newProjectName, manifest.Id), ManifestFile),
                JsonSerializer.Serialize(manifest with { ProjectName = newProjectName }, Json), ct);
        }

        var setsRoot = Path.Combine(Root, "_sets");
        if (!Directory.Exists(setsRoot)) return;

        foreach (var network in Directory.GetDirectories(setsRoot).Select(Path.GetFileName).OfType<string>())
        foreach (var set in await ListSetsAsync(network, ct))
        {
            if (set.Members.All(m => m.ProjectName != oldProjectName)) continue;

            await CommitSetAsync(set with
            {
                Members = set.Members
                    .Select(m => m.ProjectName == oldProjectName ? m with { ProjectName = newProjectName } : m)
                    .ToList()
            }, ct);
        }
    }

    // Environment backups: {BackupRoot}/_sets/{network}/{setId}/set.json

    public string SetsDirectory(string networkName) => Path.Combine(Root, "_sets", EnsureValidNetwork(networkName));

    public string SetDirectory(string networkName, string setId) => Path.Combine(SetsDirectory(networkName), EnsureValidId(setId));

    public async Task CommitSetAsync(BackupSetManifest manifest, CancellationToken ct)
    {
        var directory = SetDirectory(manifest.NetworkName, manifest.Id);
        var partial = directory + ".partial";
        Directory.CreateDirectory(partial);
        await File.WriteAllTextAsync(Path.Combine(partial, BackupSetManifest.FileName), JsonSerializer.Serialize(manifest, Json), ct);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.Move(partial, directory);
    }

    /// <summary>Environment backups of an environment, newest first.</summary>
    public async Task<List<BackupSetManifest>> ListSetsAsync(string networkName, CancellationToken ct)
    {
        var directory = SetsDirectory(networkName);
        if (!Directory.Exists(directory)) return [];

        var sets = new List<BackupSetManifest>();
        foreach (var setDirectory in Directory.GetDirectories(directory).Where(d => !d.EndsWith(".partial", StringComparison.Ordinal)))
        {
            if (await TryReadSetAsync(setDirectory, ct) is { } set)
                sets.Add(set);
        }

        return sets.OrderByDescending(s => s.Id, StringComparer.Ordinal).ToList();
    }

    public Task<BackupSetManifest?> GetSetAsync(string networkName, string setId, CancellationToken ct)
        => TryReadSetAsync(SetDirectory(networkName, setId), ct);

    /// <summary>Ids of every environment backup there is; their member backups are kept as long as they are.</summary>
    public HashSet<string> AllSetIds()
    {
        var root = Path.Combine(Root, "_sets");
        return Directory.Exists(root)
            ? Directory.GetDirectories(root).SelectMany(Directory.GetDirectories)
                .Select(Path.GetFileName).OfType<string>()
                .Where(name => !name.EndsWith(".partial", StringComparison.Ordinal))
                .ToHashSet(StringComparer.Ordinal)
            : [];
    }

    /// <summary>Deletes an environment backup together with its member backups.</summary>
    public void DeleteSet(BackupSetManifest set)
    {
        foreach (var member in set.Members)
            Delete(member.ProjectName, member.BackupId);

        var directory = SetDirectory(set.NetworkName, set.Id);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    /// <summary>Keeps the newest environment backups per reason, deleting the rest with their members.</summary>
    public async Task ApplySetRetentionAsync(string networkName, CancellationToken ct)
    {
        foreach (var group in (await ListSetsAsync(networkName, ct)).GroupBy(s => s.Reason))
        {
            var keep = RetentionFor(group.Key);
            if (keep <= 0) continue;

            foreach (var expired in group.Skip(keep))
            {
                DeleteSet(expired);
                logger.LogInformation("Deleted environment backup {Id} of {Network} past its retention.", expired.Id, networkName);
            }
        }
    }

    private async Task<BackupSetManifest?> TryReadSetAsync(string directory, CancellationToken ct)
    {
        var path = Path.Combine(directory, BackupSetManifest.FileName);
        if (!File.Exists(path)) return null;

        try
        {
            var set = JsonSerializer.Deserialize<BackupSetManifest>(await File.ReadAllTextAsync(path, ct), Json);
            return set is { FormatVersion: <= BackupSetManifest.CurrentFormat } ? set : null;
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Skipped unreadable environment backup {Path}.", path);
            return null;
        }
    }

    /// <summary>Environment names are used in paths; anything that could leave the folder is refused.</summary>
    public static string EnsureValidNetwork(string networkName)
    {
        if (string.IsNullOrWhiteSpace(networkName) || networkName.StartsWith('.') ||
            networkName.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            throw new ArgumentException($"'{networkName}' is not an environment name.", nameof(networkName));
        return networkName;
    }

    /// <summary>Removes unfinished backups and imports left by an interrupted run.</summary>
    public void CleanUpUnfinished()
    {
        if (!Directory.Exists(Root)) return;

        var staging = Path.Combine(Root, "_staging");
        if (Directory.Exists(staging))
            Abort(staging);

        foreach (var partial in Directory.GetDirectories(Root).SelectMany(Directory.GetDirectories)
                     .Where(d => Path.GetFileName(d).StartsWith('.')))
            Abort(partial);
    }

    /// <summary>
    /// Keeps the newest backups per reason and deletes the rest. Backups that belong to an
    /// environment backup stay as long as it does.
    /// </summary>
    public async Task ApplyRetentionAsync(string projectName, IReadOnlySet<string> keptBySets, CancellationToken ct)
    {
        foreach (var group in (await ListAsync(projectName, ct)).GroupBy(m => m.Reason))
        {
            var keep = RetentionFor(group.Key);
            if (keep <= 0) continue;

            foreach (var expired in group.Skip(keep).Where(m => m.SetId is null || !keptBySets.Contains(m.SetId)))
            {
                Delete(projectName, expired.Id);
                logger.LogInformation("Deleted backup {Id} of {Project} ({Reason}) past its retention.",
                    expired.Id, projectName, expired.Reason);
            }
        }
    }

    public int RetentionFor(BackupReason reason) => reason switch
    {
        BackupReason.Manual => options.Value.BackupRetentionManual,
        BackupReason.Scheduled => options.Value.BackupRetentionScheduled,
        BackupReason.BeforeUpdate => options.Value.BackupRetentionBeforeUpdate,
        BackupReason.BeforeRestore => options.Value.BackupRetentionBeforeRestore,
        _ => 0
    };

    public static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
    }

    private async Task<BackupManifest?> TryReadAsync(string directory, CancellationToken ct)
    {
        var path = Path.Combine(directory, ManifestFile);
        if (!File.Exists(path)) return null;

        try
        {
            var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(path, ct), Json);
            return manifest is { FormatVersion: <= BackupManifest.CurrentFormat } ? manifest : null;
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Skipped unreadable backup manifest {Path}.", path);
            return null;
        }
    }

    /// <summary>Backup ids are generated here; anything else in a path is refused.</summary>
    public static string EnsureValidId(string backupId)
    {
        if (string.IsNullOrWhiteSpace(backupId) || backupId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-')))
            throw new ArgumentException($"'{backupId}' is not a backup id.", nameof(backupId));
        return backupId;
    }
}
