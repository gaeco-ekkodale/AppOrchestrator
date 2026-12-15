// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Text;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <inheritdoc cref="IDockerCliRunner"/>
public class DockerCliRunner(
    ILogger<DockerCliRunner> logger,
    IOptions<OrchestratorOptions> options)
    : IDockerCliRunner
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);

    private readonly OrchestratorOptions _options = options.Value;

    /// <inheritdoc/>
    public async Task<DockerCliResult> RunAsync(
        IReadOnlyList<string> arguments,
        string? stdin = null,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _options.DockerCliPath,
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = psi };

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        // Both streams are drained while the process runs. Reading them only after exit
        // deadlocks as soon as a process fills a pipe buffer.
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (stdin is not null)
        {
            await process.StandardInput.WriteAsync(stdin);
            process.StandardInput.Close();
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(CommandTimeout);

        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            KillQuietly(process);

            if (ct.IsCancellationRequested)
                throw;

            return new DockerCliResult(-1, stdout.ToString(),
                $"docker timed out after {CommandTimeout.TotalSeconds:0} seconds.");
        }

        process.WaitForExit(5000);
        return new DockerCliResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private void KillQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not kill docker CLI process.");
        }
    }
}
