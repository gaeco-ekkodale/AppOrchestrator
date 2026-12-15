// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gaeco.AppOrchestrator.Module.Platform;

/// <summary>
/// Registers a package's services with the platform host of its environment.
///
/// Before a deploy it sends every <c>app.*</c> label per service and the package files in
/// <see cref="PlatformHostOptions.FilesFolder"/>, and gets back the variables some services need
/// (prepare); the outcome of the operation follows as commit or abort. What the labels and files
/// mean is the platform host's business, not the orchestrator's.
///
/// The prepare is <c>multipart/form-data</c>: the field <c>request</c> with stack and labels as JSON,
/// and per file a field with a file name, its name the path below the folder, percent-encoded. The
/// files are streamed from disk.
/// </summary>
internal sealed class PlatformRegistrationHook(
    IPlatformHostLocator locator,
    IPlatformHostClient client,
    IOptions<PlatformHostOptions> options,
    ILogger<PlatformRegistrationHook> logger)
    : IStackLifecycleHook
{
    private const string LabelPrefix = "app.";

    public string Name => "platform-registration";

    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?> OnBeforeDeployAsync(
        StackDeployment deployment, CancellationToken ct)
    {
        // Custom stacks have no package id, and the host does not register itself.
        if (deployment.PackageId is null || deployment.Services.Values.Any(PlatformHost.IsHost))
            return null;

        var services = deployment.Services
            .Select(s => (s.Key, Labels: s.Value
                .Where(l => l.Key.StartsWith(LabelPrefix, StringComparison.Ordinal))
                .ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal)))
            .Where(s => s.Labels.Count > 0)
            .ToDictionary(s => s.Key, s => s.Labels, StringComparer.Ordinal);

        var files = ListFiles(deployment.PackageFilesPath);
        if (services.Count == 0 && files.Count == 0)
            return null;

        var host = await RequireHostAsync(deployment, ct);
        deployment.Reporter.Report("Registering with the platform host");

        using var form = PrepareForm(new PrepareRequest(deployment.DockerProjectName, services), files);
        using var response = await SendAsync(deployment, host, HttpMethod.Put,
            $"/api/apps/{Uri.EscapeDataString(deployment.PackageId)}/deployments/{deployment.OperationId}",
            form, ct);

        if (!response.IsSuccessStatusCode)
            throw new StackLifecycleBlockingException(Name,
                $"The platform host refused the registration of '{deployment.PackageId}': " +
                PlatformHostMessages.From(await response.Content.ReadAsStringAsync(ct)));

        var prepared = await response.Content.ReadFromJsonAsync<PrepareResponse>(ct);
        return prepared?.Services?.ToDictionary(
                   s => s.Key, s => (IReadOnlyDictionary<string, string>)s.Value, StringComparer.Ordinal)
               ?? new Dictionary<string, IReadOnlyDictionary<string, string>>();
    }

    public Task OnDeploySucceededAsync(StackDeployment deployment, CancellationToken ct)
        => EndAsync(deployment, "commit", ct);

    public Task OnDeployFailedAsync(StackDeployment deployment, CancellationToken ct)
        => EndAsync(deployment, "abort", ct);

    public Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Only an explicit removal uninstalls an app; a stopped or missing container does not.
    /// The stack is already gone, so a failure is reported, never blocking.
    /// </summary>
    public async Task OnAfterDeleteAsync(StackLifecycleContext context, CancellationToken ct)
    {
        if (context.PackageId is null || string.IsNullOrWhiteSpace(context.NetworkName))
            return;

        var (host, error) = await locator.FindAsync(context.NetworkName, ct);
        if (host is null)
        {
            logger.LogInformation("Not uninstalling {Package} from the platform host: {Reason}", context.PackageId, error);
            return;
        }

        using var response = await client.SendAsync(HttpMethod.Delete, host, context.NetworkName,
            $"/api/apps/{Uri.EscapeDataString(context.PackageId)}", null, ct);

        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
        {
            var message = PlatformHostMessages.From(await response.Content.ReadAsStringAsync(ct));
            logger.LogWarning("The platform host did not uninstall {Package}: {Status} {Message}",
                context.PackageId, (int)response.StatusCode, message);
            context.Reporter.Log("stderr", $"The platform host did not uninstall '{context.PackageId}': {message}");
        }
    }

    /// <summary>Commit or abort. Both are idempotent on the host, so a repeat is harmless.</summary>
    private async Task EndAsync(StackDeployment deployment, string outcome, CancellationToken ct)
    {
        if (deployment.PackageId is null)
            return;

        var (host, error) = await locator.FindAsync(deployment.NetworkName, ct);
        if (host is null)
            throw new InvalidOperationException($"The {outcome} of '{deployment.PackageId}' did not reach the platform host: {error}");

        using var response = await client.SendAsync(HttpMethod.Post, host, deployment.NetworkName,
            $"/api/apps/{Uri.EscapeDataString(deployment.PackageId)}/deployments/{deployment.OperationId}/{outcome}", null, ct);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"The platform host did not accept the {outcome} of '{deployment.PackageId}': " +
                PlatformHostMessages.From(await response.Content.ReadAsStringAsync(ct)));
    }

    /// <summary>
    /// The host must run before a package that registers with it: what it hands back (a client
    /// and its secret, for instance) is what the services need to start. Deploying without it
    /// would only leave services that fail on their own, so the deploy is refused and says what
    /// comes first.
    /// </summary>
    private async Task<PlatformHostEndpoint> RequireHostAsync(StackDeployment deployment, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deployment.NetworkName))
            throw new StackLifecycleBlockingException(Name,
                $"'{deployment.PackageId}' needs the platform host of an environment; put the stack into one.");

        var (host, error) = await locator.FindAsync(deployment.NetworkName, ct);
        return host ?? throw new StackLifecycleBlockingException(Name,
            $"'{deployment.PackageId}' registers with the platform host of '{deployment.NetworkName}' before it starts, " +
            $"and there is none yet: {error} Deploy or start the platform host in this environment first " +
            $"(the stack with a service labelled {PlatformHost.HostLabel}=true), then deploy '{deployment.PackageId}' again.");
    }

    private async Task<HttpResponseMessage> SendAsync(
        StackDeployment deployment, PlatformHostEndpoint host, HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        try
        {
            return await client.SendAsync(method, host, deployment.NetworkName, path, content, ct);
        }
        catch (PlatformHostKeyException ex)
        {
            throw new StackLifecycleBlockingException(Name, ex.Message, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new StackLifecycleBlockingException(Name,
                $"The platform host of '{deployment.NetworkName}' could not be reached: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The files below <see cref="PlatformHostOptions.FilesFolder"/> of the package files: per path
    /// relative to that folder with <c>/</c> the file on disk; none when the package has no such folder.
    /// </summary>
    private SortedDictionary<string, string> ListFiles(string? packageFilesPath)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var folderName = options.Value.FilesFolder;
        if (string.IsNullOrWhiteSpace(packageFilesPath) || string.IsNullOrWhiteSpace(folderName))
            return files;

        var folder = Path.GetFullPath(Path.Combine(packageFilesPath, folderName));
        if (!Directory.Exists(folder))
            return files;

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(folder, file).Replace('\\', '/')] = file;
        return files;
    }

    /// <summary>The form of the prepare; each file is read from disk while the request is sent.</summary>
    private static MultipartFormDataContent PrepareForm(PrepareRequest request, SortedDictionary<string, string> files)
    {
        var json = new StringContent(JsonSerializer.Serialize(request, JsonSerializerOptions.Web), Encoding.UTF8, "application/json");
        var form = new MultipartFormDataContent { { json, "request" } };
        foreach (var (path, file) in files)
        {
            var content = new StreamContent(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan), 81920);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            // Percent-encoded: a path may hold any character, a header only ASCII.
            content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
            {
                Name = $"\"{Uri.EscapeDataString(path)}\"",
                FileName = $"\"{Uri.EscapeDataString(Path.GetFileName(path))}\"",
            };
            form.Add(content);
        }
        return form;
    }

    private sealed record PrepareRequest(string Stack, Dictionary<string, Dictionary<string, string>> Services);

    private sealed record PrepareResponse(Dictionary<string, Dictionary<string, string>>? Services);
}
