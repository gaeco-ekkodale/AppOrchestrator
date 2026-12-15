// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;
using System.Formats.Tar;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>Packs and unpacks a data folder as TAR, with owners and permissions.</summary>
public interface ITarArchiver
{
    Task CreateAsync(string sourceDirectory, string tarPath, CancellationToken ct);

    /// <summary>Unpacks into an existing, empty directory after checking every entry stays inside it.</summary>
    Task ExtractAsync(string tarPath, string targetDirectory, CancellationToken ct);
}

/// <summary>
/// Uses the system <c>tar</c>: it is the one tool that keeps owners and permissions on both
/// sides, and a database folder restored without them does not start. Every archive is
/// read with .NET first, so an entry that would land outside the target is refused before
/// anything is written.
/// </summary>
public class TarArchiver(ILogger<TarArchiver> logger) : ITarArchiver
{
    // The archive is named relative to the working directory: GNU tar reads "C:\..." as a
    // remote host, which matters on Windows development machines.
    public Task CreateAsync(string sourceDirectory, string tarPath, CancellationToken ct)
        => RunAsync(Path.GetDirectoryName(Path.GetFullPath(tarPath))!,
            ["-cpf", Path.GetFileName(tarPath), "-C", Path.GetFullPath(sourceDirectory), "."], ct);

    public async Task ExtractAsync(string tarPath, string targetDirectory, CancellationToken ct)
    {
        await EnsureContainedAsync(tarPath, ct);
        await RunAsync(Path.GetDirectoryName(Path.GetFullPath(tarPath))!,
            ["-xpf", Path.GetFileName(tarPath), "-C", Path.GetFullPath(targetDirectory)], ct);
    }

    /// <summary>Refuses absolute paths, <c>..</c> and links that point outside the archive.</summary>
    public static async Task EnsureContainedAsync(string tarPath, CancellationToken ct)
    {
        await using var stream = File.OpenRead(tarPath);
        await using var reader = new TarReader(stream);

        while (await reader.GetNextEntryAsync(copyData: false, ct) is { } entry)
        {
            if (!IsContained(entry.Name))
                throw new InvalidDataException($"The archive entry '{entry.Name}' points outside its folder.");

            if (entry.EntryType is TarEntryType.SymbolicLink or TarEntryType.HardLink &&
                !IsContained(entry.EntryType == TarEntryType.SymbolicLink
                    ? CombineRelative(Path.GetDirectoryName(entry.Name) ?? "", entry.LinkName)
                    : entry.LinkName))
                throw new InvalidDataException($"The archive link '{entry.Name}' points outside its folder.");
        }
    }

    private static bool IsContained(string path)
    {
        if (string.IsNullOrEmpty(path) || path.StartsWith('/') || path.StartsWith('\\') || Path.IsPathRooted(path))
            return false;

        var depth = 0;
        foreach (var part in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..") depth--;
            else if (part != ".") depth++;
            if (depth < 0) return false;
        }

        return true;
    }

    private static string CombineRelative(string directory, string link)
        => link.StartsWith('/') ? link : (string.IsNullOrEmpty(directory) ? link : directory.Replace('\\', '/') + "/" + link);

    private async Task RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("tar")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start tar.");
        var stderr = process.StandardError.ReadToEndAsync(ct);
        _ = process.StandardOutput.ReadToEndAsync(ct);

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        if (process.ExitCode != 0)
        {
            var error = (await stderr).Trim();
            logger.LogError("tar {Arguments} failed ({Code}): {Error}", string.Join(' ', arguments), process.ExitCode, error);
            throw new IOException($"tar failed: {error}");
        }
    }
}
