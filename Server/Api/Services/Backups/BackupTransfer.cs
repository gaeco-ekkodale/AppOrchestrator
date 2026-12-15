// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.IO.Compression;
using System.Text.Json;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>What an export file holds.</summary>
public sealed record BackupExportInfo
{
    public int FormatVersion { get; init; } = 1;

    /// <summary><c>Stack</c> for one backup, <c>Set</c> for an environment backup.</summary>
    public required string Type { get; init; }

    /// <summary>Id of the stack backup or of the set.</summary>
    public required string Id { get; init; }

    public required DateTime ExportedAt { get; init; }
}

/// <summary>What an import put into the store.</summary>
/// <param name="RootFiles">Other files at the top of the export, by name (e.g. the description of a set).</param>
public sealed record ImportedBackup(
    string Type, string Id, IReadOnlyList<BackupManifest> Backups, IReadOnlyDictionary<string, string> RootFiles);

/// <summary>
/// Moves backups between instances as one file: a ZIP with <c>export.json</c> and the backup
/// directories under <c>stacks/{project}/{id}/</c>, optionally encrypted with a password.
/// ZIP outside because it opens everywhere; the data inside stays TAR because ZIP cannot
/// carry owners and permissions.
/// </summary>
public class BackupTransfer(BackupStore store, IStackBackups stackBackups, ILogger<BackupTransfer> logger)
{
    public const string InfoFile = "export.json";
    public const string StacksFolder = "stacks";
    private static readonly TimeSpan ExportLifetime = TimeSpan.FromDays(1);

    public string ExportDirectory => Path.Combine(store.Root, "_exports");

    /// <summary>The export file of a backup, if one was made and has not expired.</summary>
    public string? FindExport(string ownerKey, string id)
    {
        foreach (var extension in new[] { ".zip", ".aobk" })
        {
            var path = Path.Combine(ExportDirectory, ownerKey, id + extension);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    /// <summary>
    /// Writes the export of the given backups. <paramref name="ownerKey"/> groups exports (the
    /// project, or the environment of a set) so a download finds them again.
    /// </summary>
    public async Task<string> ExportAsync(
        string ownerKey,
        BackupExportInfo info,
        IReadOnlyList<BackupManifest> backups,
        IReadOnlyDictionary<string, string> extraFiles,
        string? password,
        CancellationToken ct)
    {
        RemoveExpiredExports();

        var directory = Path.Combine(ExportDirectory, ownerKey);
        Directory.CreateDirectory(directory);
        var zipPath = Path.Combine(directory, "." + info.Id + ".zip.partial");

        await using (var zipStream = File.Create(zipPath))
        using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create))
        {
            await WriteEntryAsync(zip, InfoFile, JsonSerializer.Serialize(info, BackupStore.Json), ct);
            foreach (var (name, content) in extraFiles)
                await WriteEntryAsync(zip, name, content, ct);

            foreach (var manifest in backups)
            {
                await stackBackups.VerifyAsync(manifest, ct);
                var source = store.BackupDirectory(manifest.ProjectName, manifest.Id);
                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
                    zip.CreateEntryFromFile(file, $"{StacksFolder}/{manifest.ProjectName}/{manifest.Id}/{relative}", CompressionLevel.Fastest);
                }
            }
        }

        foreach (var stale in new[] { ".zip", ".aobk" }.Select(e => Path.Combine(directory, info.Id + e)).Where(File.Exists))
            File.Delete(stale);

        if (password is null)
        {
            var final = Path.Combine(directory, info.Id + ".zip");
            File.Move(zipPath, final);
            return final;
        }

        var encrypted = Path.Combine(directory, info.Id + ".aobk");
        await using (var input = File.OpenRead(zipPath))
        await using (var output = File.Create(encrypted))
            await BackupEncryption.EncryptAsync(input, output, password, ct);
        File.Delete(zipPath);
        return encrypted;
    }

    /// <summary>
    /// Takes an uploaded export into the store. Every path is checked, every backup verified,
    /// and nothing lands in the store unless all of them pass.
    /// </summary>
    public async Task<ImportedBackup> ImportAsync(Stream upload, string? password, CancellationToken ct)
    {
        var staging = Path.Combine(store.Root, "_staging", BackupStore.NewId(DateTime.UtcNow));
        Directory.CreateDirectory(staging);

        try
        {
            var uploadPath = Path.Combine(staging, "upload");
            await using (var file = File.Create(uploadPath))
                await upload.CopyToAsync(file, ct);

            var zipPath = uploadPath;
            if (await BackupEncryption.IsEncryptedAsync(uploadPath, ct))
            {
                if (string.IsNullOrEmpty(password))
                    throw new InvalidDataException("This export is encrypted. Send its password.");

                zipPath = Path.Combine(staging, "upload.zip");
                await using var input = File.OpenRead(uploadPath);
                await using var output = File.Create(zipPath);
                await BackupEncryption.DecryptAsync(input, output, password, ct);
            }

            var content = Path.Combine(staging, "content");
            ExtractZip(zipPath, content);

            var info = JsonSerializer.Deserialize<BackupExportInfo>(
                await File.ReadAllTextAsync(Path.Combine(content, InfoFile), ct), BackupStore.Json)
                ?? throw new InvalidDataException("The export has no description.");

            var manifests = new List<BackupManifest>();
            var stacksRoot = Path.Combine(content, StacksFolder);
            foreach (var projectDirectory in Directory.Exists(stacksRoot) ? Directory.GetDirectories(stacksRoot) : [])
            foreach (var backupDirectory in Directory.GetDirectories(projectDirectory))
            {
                var manifest = JsonSerializer.Deserialize<BackupManifest>(
                    await File.ReadAllTextAsync(Path.Combine(backupDirectory, BackupStore.ManifestFile), ct), BackupStore.Json)
                    ?? throw new InvalidDataException("A backup in the export has no manifest.");

                if (manifest.FormatVersion > BackupManifest.CurrentFormat)
                    throw new InvalidDataException("The export was written by a newer orchestrator.");
                if (manifest.ProjectName != Path.GetFileName(projectDirectory) || manifest.Id != Path.GetFileName(backupDirectory))
                    throw new InvalidDataException("A backup in the export does not match its folder.");

                manifests.Add(manifest);
            }

            foreach (var manifest in manifests)
            {
                var target = store.BackupDirectory(manifest.ProjectName, manifest.Id);
                if (Directory.Exists(target))
                    throw new InvalidOperationException($"Backup {manifest.Id} of {manifest.ProjectName} already exists here.");
            }

            // All checked: move into the store, marked as imported.
            var imported = new List<BackupManifest>();
            foreach (var manifest in manifests)
            {
                var source = Path.Combine(stacksRoot, manifest.ProjectName, manifest.Id);
                var asImported = manifest with { Reason = BackupReason.Imported };
                await File.WriteAllTextAsync(Path.Combine(source, BackupStore.ManifestFile),
                    JsonSerializer.Serialize(asImported, BackupStore.Json), ct);

                Directory.CreateDirectory(store.StackDirectory(manifest.ProjectName));
                Directory.Move(source, store.BackupDirectory(manifest.ProjectName, manifest.Id));

                try
                {
                    await stackBackups.VerifyAsync(asImported, ct);
                }
                catch
                {
                    store.Delete(manifest.ProjectName, manifest.Id);
                    throw;
                }

                imported.Add(asImported);
            }

            var rootFiles = new Dictionary<string, string>();
            foreach (var file in Directory.GetFiles(content).Where(f => Path.GetFileName(f) != InfoFile))
                rootFiles[Path.GetFileName(file)] = await File.ReadAllTextAsync(file, ct);

            if (info.Type == "Set")
            {
                var set = rootFiles.TryGetValue(BackupSetManifest.FileName, out var json)
                    ? JsonSerializer.Deserialize<BackupSetManifest>(json, BackupStore.Json)
                    : null;
                if (set is null || set.Members.Any(m => imported.All(b => b.Id != m.BackupId)))
                    throw new InvalidDataException("The environment backup in the export is incomplete.");

                await store.CommitSetAsync(set with { Reason = BackupReason.Imported }, ct);
            }

            logger.LogInformation("Imported {Type} {Id} with {Count} backups.", info.Type, info.Id, imported.Count);
            return new ImportedBackup(info.Type, info.Id, imported, rootFiles);
        }
        finally
        {
            try
            {
                Directory.Delete(staging, recursive: true);
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Could not remove the import staging folder {Path}.", staging);
            }
        }
    }

    private static void ExtractZip(string zipPath, string target)
    {
        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;

        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            var destination = Path.GetFullPath(Path.Combine(target, entry.FullName));
            if (!destination.StartsWith(root, StringComparison.Ordinal))
                throw new InvalidDataException($"The export entry '{entry.FullName}' points outside the export.");

            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: false);
        }
    }

    private static async Task WriteEntryAsync(ZipArchive zip, string name, string content, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        await using var writer = new StreamWriter(entry.Open());
        await writer.WriteAsync(content.AsMemory(), ct);
    }

    private void RemoveExpiredExports()
    {
        if (!Directory.Exists(ExportDirectory)) return;

        foreach (var file in Directory.GetFiles(ExportDirectory, "*", SearchOption.AllDirectories))
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > ExportLifetime)
                File.Delete(file);
        }
    }
}
