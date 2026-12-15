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
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Gaeco.AppOrchestrator.Abstractions.Environments;
using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Module.Platform;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Platform;

/// <summary>The registration against a fake platform host that answers like the real one.</summary>
public class PlatformRegistrationHookTests
{
    private const string HostUrl = "http://orch-prod-platformconfig-server-1:8080";

    private static readonly Guid OperationId = Guid.Parse("7b1d9a52-3c5e-4f0a-9d1e-2a6b8c4f0e11");

    private readonly FakePlatformHost _host = new();
    private readonly IPlatformHostLocator _locator = Substitute.For<IPlatformHostLocator>();
    private readonly List<(string Stream, string Text)> _lines = [];

    public PlatformRegistrationHookTests()
    {
        _locator.FindAsync("prod", Arg.Any<CancellationToken>()).Returns((new PlatformHostEndpoint(HostUrl, "key-of-prod"), (string?)null));
    }

    [Fact]
    public async Task Prepare_SendsEveryAppLabelPerService_AndReturnsTheHostsVariables()
    {
        _host.Respond(HttpMethod.Put, $"/api/apps/usecase/deployments/{OperationId}", HttpStatusCode.OK,
            """{ "services": { "usecase-server": { "KEYCLOAK_CLIENT_ID": "core-use-case", "KEYCLOAK_CLIENT_SECRET": "from-the-host" } } }""");

        var variables = await Hook().OnBeforeDeployAsync(Deployment(), TestContext.Current.CancellationToken);

        Assert.Equal("from-the-host", variables!["usecase-server"]["KEYCLOAK_CLIENT_SECRET"]);

        var request = _host.Requests.Single();
        Assert.Equal("key-of-prod", request.Key);
        var form = await FormAsync(request);
        Assert.Null(form["request"].FileName);
        using var body = JsonDocument.Parse(form["request"].Content);
        Assert.Equal("orch-prod-usecase", body.RootElement.GetProperty("stack").GetString());
        var services = body.RootElement.GetProperty("services");
        Assert.Equal("true", services.GetProperty("usecase-server").GetProperty("app.client.kafka").GetString());
        Assert.False(services.GetProperty("usecase-server").TryGetProperty("traefik.enable", out _));
        Assert.Equal("/usecase", services.GetProperty("usecase-client").GetProperty("app.mfe.route").GetString());
        Assert.False(services.TryGetProperty("usecase-db", out _));
    }

    /// <summary>
    /// The files of the package's files folder go with the prepare, each a field with a file name, named by its path
    /// below the folder, percent-encoded.
    /// </summary>
    [Fact]
    public async Task Prepare_SendsTheFilesOfTheFilesFolder_AndNothingElse()
    {
        var packageFiles = Directory.CreateTempSubdirectory("package_files-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(packageFiles, "gaeco", "extra"));
            File.WriteAllText(Path.Combine(packageFiles, "gaeco", "mont-usecase.ttl"), "ttl");
            File.WriteAllText(Path.Combine(packageFiles, "gaeco", "extra", "mont-usecase.guideline"), "{}");
            File.WriteAllText(Path.Combine(packageFiles, "gaeco", "Gebäude.ttl"), "ä");
            File.WriteAllText(Path.Combine(packageFiles, "seed.sql"), "select 1");
            _host.Respond(HttpMethod.Put, $"/api/apps/usecase/deployments/{OperationId}", HttpStatusCode.OK, """{ "services": {} }""");

            await Hook().OnBeforeDeployAsync(Deployment() with { PackageFilesPath = packageFiles }, TestContext.Current.CancellationToken);

            var form = await FormAsync(_host.Requests.Single());
            var files = form.Where(f => f.Value.FileName is not null)
                .ToDictionary(f => Uri.UnescapeDataString(f.Key), f => f.Value.Content);
            Assert.Equal(["Gebäude.ttl", "extra/mont-usecase.guideline", "mont-usecase.ttl"], files.Keys.Order(StringComparer.Ordinal));
            Assert.Equal("ttl", files["mont-usecase.ttl"]);
            Assert.Equal("ä", files["Gebäude.ttl"]);
            Assert.Equal(["Gebäude.ttl", "extra/mont-usecase.guideline", "mont-usecase.ttl", "request"],
                form.Keys.Select(Uri.UnescapeDataString).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(packageFiles, recursive: true);
        }
    }

    [Fact]
    public async Task APrepareTheHostRefuses_BlocksTheDeploy_WithTheHostsMessage()
    {
        _host.Respond(HttpMethod.Put, $"/api/apps/usecase/deployments/{OperationId}", HttpStatusCode.BadRequest,
            """{ "errors": { "usecase-server": ["Role 'x' names a realm role."] } }""");

        var ex = await Assert.ThrowsAsync<StackLifecycleBlockingException>(() =>
            Hook().OnBeforeDeployAsync(Deployment(), TestContext.Current.CancellationToken));

        Assert.Contains("usecase-server: Role 'x' names a realm role.", ex.UserMessage);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task AConflictOrAnUnavailableHost_BlocksTheDeploy_WithTheHostsOwnMessage(HttpStatusCode status)
    {
        _host.Respond(HttpMethod.Put, $"/api/apps/usecase/deployments/{OperationId}", status,
            """{ "statusCode": 409, "errors": { "generalErrors": ["The client id core-use-case belongs to another package."] } }""");

        var ex = await Assert.ThrowsAsync<StackLifecycleBlockingException>(() =>
            Hook().OnBeforeDeployAsync(Deployment(), TestContext.Current.CancellationToken));

        Assert.EndsWith(": The client id core-use-case belongs to another package.", ex.UserMessage);
    }

    [Fact]
    public async Task WithoutAHostInTheEnvironment_AStackWithAppLabels_IsBlocked()
    {
        _locator.FindAsync("prod", Arg.Any<CancellationToken>())
            .Returns(((PlatformHostEndpoint?)null, (string?)"no container with the label 'orchestrator.platform=true' runs in the network 'prod'."));

        var ex = await Assert.ThrowsAsync<StackLifecycleBlockingException>(() =>
            Hook().OnBeforeDeployAsync(Deployment(), TestContext.Current.CancellationToken));

        Assert.Contains("orchestrator.platform=true", ex.UserMessage);
        // Says what has to come first.
        Assert.Contains("Deploy or start the platform host in this environment first", ex.UserMessage);
        Assert.Empty(_host.Requests);
    }

    [Fact]
    public async Task AnUnreachableHost_BlocksTheDeploy()
    {
        _host.Unreachable = true;

        await Assert.ThrowsAsync<StackLifecycleBlockingException>(() =>
            Hook().OnBeforeDeployAsync(Deployment(), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("custom stack")]
    [InlineData("no app labels")]
    [InlineData("the host itself")]
    public async Task StacksWithNothingToRegister_StayOut(string which)
    {
        var deployment = which switch
        {
            "custom stack" => Deployment() with { PackageId = null },
            "no app labels" => Deployment() with { Services = Services(("db", "image.kind", "postgres")) },
            _ => Deployment() with { Services = Services(("platformconfig-server", "orchestrator.platform", "true"), ("platformconfig-server", "app.client", "")) }
        };

        Assert.Null(await Hook().OnBeforeDeployAsync(deployment, TestContext.Current.CancellationToken));
        Assert.Empty(_host.Requests);
    }

    [Fact]
    public async Task Success_IsACommit_AndFailure_AnAbort_OfTheSameOperation()
    {
        _host.Respond(HttpMethod.Post, $"/api/apps/usecase/deployments/{OperationId}/commit", HttpStatusCode.OK);
        _host.Respond(HttpMethod.Post, $"/api/apps/usecase/deployments/{OperationId}/abort", HttpStatusCode.OK);

        await Hook().OnDeploySucceededAsync(Deployment(), TestContext.Current.CancellationToken);
        await Hook().OnDeployFailedAsync(Deployment(), TestContext.Current.CancellationToken);

        Assert.Equal(
            [$"POST /api/apps/usecase/deployments/{OperationId}/commit", $"POST /api/apps/usecase/deployments/{OperationId}/abort"],
            _host.Requests.Select(r => $"{r.Method} {r.Path}"));
    }

    [Fact]
    public async Task ACommitTheHostRefuses_IsAFailureTheCoreLogs()
    {
        _host.Respond(HttpMethod.Post, $"/api/apps/usecase/deployments/{OperationId}/commit", HttpStatusCode.InternalServerError, "Keycloak down");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Hook().OnDeploySucceededAsync(Deployment(), TestContext.Current.CancellationToken));

        Assert.Contains("Keycloak down", ex.Message);
    }

    [Fact]
    public async Task RemovingTheStack_UninstallsTheApp()
    {
        _host.Respond(HttpMethod.Delete, "/api/apps/usecase", HttpStatusCode.NoContent);

        await Hook().OnAfterDeleteAsync(Removed(), TestContext.Current.CancellationToken);

        Assert.Equal("DELETE /api/apps/usecase", _host.Requests.Select(r => $"{r.Method} {r.Path}").Single());
    }

    [Fact]
    public async Task UninstallingAnAppTheHostDoesNotKnow_IsFine()
    {
        _host.Respond(HttpMethod.Delete, "/api/apps/usecase", HttpStatusCode.NotFound);

        await Hook().OnAfterDeleteAsync(Removed(), TestContext.Current.CancellationToken);

        Assert.Empty(_lines);
    }

    /// <summary>The fields of a multipart/form-data request: per field name its file name and content.</summary>
    private static async Task<Dictionary<string, (string? FileName, string Content)>> FormAsync(
        (HttpMethod Method, string Path, string? Key, string? ContentType, byte[]? Body) request)
    {
        var boundary = HeaderUtilities.RemoveQuotes(MediaTypeHeaderValue.Parse(request.ContentType).Boundary).Value!;
        var reader = new MultipartReader(boundary, new MemoryStream(request.Body!));
        var fields = new Dictionary<string, (string?, string)>();
        while (await reader.ReadNextSectionAsync(TestContext.Current.CancellationToken) is { } section)
        {
            var disposition = ContentDispositionHeaderValue.Parse(section.ContentDisposition);
            using var content = new StreamReader(section.Body, Encoding.UTF8);
            fields[HeaderUtilities.RemoveQuotes(disposition.Name).Value!] = (
                disposition.FileName.HasValue ? HeaderUtilities.RemoveQuotes(disposition.FileName).Value : null,
                await content.ReadToEndAsync(TestContext.Current.CancellationToken));
        }
        return fields;
    }

    private PlatformRegistrationHook Hook()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_host, disposeHandler: false));

        return new PlatformRegistrationHook(_locator, new PlatformHostClient(factory, new EnvironmentNotices()),
            Options.Create(new PlatformHostOptions()), Substitute.For<ILogger<PlatformRegistrationHook>>());
    }

    private StackDeployment Deployment() => new(
        OperationId, "orch-prod-usecase", "usecase", "prod", "usecase",
        Services(
            ("usecase-server", "app.client", ""),
            ("usecase-server", "app.client.kafka", "true"),
            ("usecase-server", "traefik.enable", "true"),
            ("usecase-client", "app.client", ""),
            ("usecase-client", "app.mfe.route", "/usecase"),
            ("usecase-db", "com.example.backup", "true")),
        new Reporter(_lines));

    private StackLifecycleContext Removed() => new(
        "orch-prod-usecase", "usecase", "prod", StackLifecycleTrigger.Deleted, new Reporter(_lines), "usecase");

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Services(
        params (string Service, string Label, string Value)[] labels)
        => labels.GroupBy(l => l.Service).ToDictionary(
            g => g.Key,
            g => (IReadOnlyDictionary<string, string>)g.ToDictionary(l => l.Label, l => l.Value));

    private sealed class Reporter(List<(string, string)> lines) : IStackLifecycleReporter
    {
        public void Report(string step) { }

        public void Log(string stream, string text) => lines.Add((stream, text));
    }
}

/// <summary>Answers like the platform host's app endpoints and writes down every request.</summary>
internal sealed class FakePlatformHost : HttpMessageHandler
{
    private readonly Dictionary<(HttpMethod, string), (HttpStatusCode Status, string? Body)> _answers = [];

    public List<(HttpMethod Method, string Path, string? Key, string? ContentType, byte[]? Body)> Requests { get; } = [];

    public bool Unreachable { get; set; }

    public void Respond(HttpMethod method, string path, HttpStatusCode status, string? body = null)
        => _answers[(method, path)] = (status, body);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Unreachable)
            throw new HttpRequestException("Connection refused");

        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
        Requests.Add((request.Method, request.RequestUri!.AbsolutePath,
            request.Headers.TryGetValues(PlatformHost.KeyHeader, out var key) ? key.Single() : null,
            request.Content?.Headers.ContentType?.ToString(), body));

        return _answers.TryGetValue((request.Method, request.RequestUri.AbsolutePath), out var answer)
            ? new HttpResponseMessage(answer.Status) { Content = new StringContent(answer.Body ?? "") }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
