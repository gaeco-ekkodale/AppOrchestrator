// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Exceptions;
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Text;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <summary>
/// Shared executor for docker compose CLI commands.
/// Applies a caller-supplied environment dictionary built by <see cref="IComposeEnvironmentBuilder"/>.
/// </summary>
/// <inheritdoc cref="IDockerComposeCommandRunner"/>
public class DockerComposeCommandRunner(
    ILogger<DockerComposeCommandRunner> logger,
    IOptions<OrchestratorOptions> options)
    : IDockerComposeCommandRunner
{
    /// <summary>Grace period granted to a killed process before its output is collected.</summary>
    private static readonly TimeSpan KillGracePeriod = TimeSpan.FromSeconds(5);

    private readonly OrchestratorOptions _options = options.Value;

    /// <inheritdoc/>
    public Task<DockerComposeCommandResult> RunComposeUpAsync(
        string workingDirectory,
        string projectName,
        Dictionary<string, string> environment,
        ComposeRecreate recreate = ComposeRecreate.WhenChanged,
        IReadOnlyList<string>? composeFiles = null,
        TimeSpan? timeout = null,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
    {
        // WorkingDirectory (container-internal path) is intentionally used as the compose
        // project directory so the CLI can locate docker-compose.yml. The stack's values
        // come in through the process environment, not a .env file.
        // The correct host-side path for volume bind-mounts is provided through
        // VOLUME_BASE_PATH in the process environment (built by IComposeEnvironmentBuilder).
        var files = composeFiles is null ? "" : string.Concat(composeFiles.Select(f => $" -f {f}"));
        var args = recreate switch
        {
            ComposeRecreate.Always => $"compose -p {projectName}{files} up -d --remove-orphans --force-recreate",
            ComposeRecreate.Never => $"compose -p {projectName}{files} up -d --remove-orphans --no-recreate",
            ComposeRecreate.WithNewAnonymousVolumes
                => $"compose -p {projectName}{files} up -d --remove-orphans --force-recreate --renew-anon-volumes",
            _ => $"compose -p {projectName}{files} up -d --remove-orphans"
        };

        return RunAsync(workingDirectory, projectName, args, environment, timeout, progress, logOutput: true, ct);
    }

    /// <inheritdoc/>
    public Task<DockerComposeCommandResult> RunComposeConfigAsync(
        string workingDirectory,
        string projectName,
        Dictionary<string, string> environment,
        CancellationToken ct = default)
        => RunAsync(workingDirectory, projectName, $"compose -p {projectName} config --format json",
            environment, timeout: null, progress: null, logOutput: false, ct);

    private async Task<DockerComposeCommandResult> RunAsync(
        string workingDirectory,
        string projectName,
        string args,
        Dictionary<string, string> environment,
        TimeSpan? timeout,
        IProgress<ComposeOutputLine>? progress,
        bool logOutput,
        CancellationToken ct)
    {
        var effectiveTimeout = timeout ?? _options.ComposeCommandTimeout;
        var command = $"{_options.DockerCliPath} {args}";

        var psi = new ProcessStartInfo
        {
            FileName = _options.DockerCliPath,
            Arguments = args,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // Apply the complete environment dictionary built by IComposeEnvironmentBuilder.
        foreach (var (key, value) in environment)
            psi.Environment[key] = value;

        var dockerHost = environment.GetValueOrDefault(IComposeEnvironmentBuilder.Keys.DockerHost, "");

        logger.LogInformation("docker {Args} [{Project}] (DOCKER_HOST={Host})",
            args, projectName, dockerHost);

        using var process = new Process { StartInfo = psi };
        var stdout = logOutput ? new OutputBuffer() : new OutputBuffer(int.MaxValue, int.MaxValue);
        var stderr = new OutputBuffer();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            stdout.Append(e.Data);
            if (!logOutput) return;
            progress?.Report(new ComposeOutputLine("stdout", e.Data));
            logger.LogDebug("[{Project}] stdout: {Line}", projectName, e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            stderr.Append(e.Data);
            progress?.Report(new ComposeOutputLine("stderr", e.Data));
            logger.LogDebug("[{Project}] stderr: {Line}", projectName, e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        // A timeout or an aborted request must not leave a detached `docker compose` running:
        // the daemon would keep mutating the stack long after nobody is listening.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(effectiveTimeout);

        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = !ct.IsCancellationRequested;
            KillProcessTree(process, projectName);

            if (!timedOut)
                throw;
        }

        // Flush the asynchronous output readers. Bounded so a wedged pipe cannot hang the caller.
        process.WaitForExit((int)KillGracePeriod.TotalMilliseconds);

        if (timedOut)
        {
            logger.LogError("docker {Args} [{Project}] timed out after {Timeout}", args, projectName, effectiveTimeout);
            throw new DockerTimeoutException(
                projectName, args, effectiveTimeout, stderr.ToString(), logOutput ? stdout.ToString() : "", command);
        }

        logger.LogInformation("docker {Args} [{Project}] exited with code {Code}",
            args, projectName, process.ExitCode);

        if (process.ExitCode != 0)
            logger.LogWarning("docker {Args} [{Project}] stderr: {Stderr}", args, projectName, stderr.ToString());

        return new DockerComposeCommandResult(process.ExitCode, stdout.ToString(), stderr.ToString(), command);
    }

    private void KillProcessTree(Process process, string projectName)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            // The process may have exited between the check and the kill; nothing left to do.
            logger.LogWarning(ex, "Could not kill docker compose process for [{Project}]", projectName);
        }
    }

    /// <summary>
    /// Keeps only the last lines, by default 200 and 32 KiB.
    /// An image pull can emit tens of thousands of progress lines; the interesting part of a
    /// failure is always at the end.
    /// </summary>
    private sealed class OutputBuffer(int maxLines = 200, int maxChars = 32 * 1024)
    {
        private readonly Queue<string> _lines = new();
        private int _chars;

        public void Append(string line)
        {
            _lines.Enqueue(line);
            _chars += line.Length + 1;

            while (_lines.Count > maxLines || (_chars > maxChars && _lines.Count > 1))
                _chars -= _lines.Dequeue().Length + 1;
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            foreach (var line in _lines)
                sb.AppendLine(line);
            return sb.ToString();
        }
    }
}
