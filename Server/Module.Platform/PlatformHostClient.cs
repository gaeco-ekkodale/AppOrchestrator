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
using Gaeco.AppOrchestrator.Abstractions.Environments;

namespace Gaeco.AppOrchestrator.Module.Platform;

/// <summary>Calls the platform host of an environment with the key of its label.</summary>
public interface IPlatformHostClient
{
    /// <exception cref="PlatformHostKeyException">The host has no key, or it answers 401.</exception>
    Task<HttpResponseMessage> SendAsync(
        HttpMethod method, PlatformHostEndpoint host, string environment, string path, HttpContent? content, CancellationToken ct);
}

/// <summary>
/// A missing or refused key stays as a notice at the environment until the host accepts a call again.
/// </summary>
internal sealed class PlatformHostClient(IHttpClientFactory httpClientFactory, IEnvironmentNotices notices)
    : IPlatformHostClient
{
    internal const string HttpClientName = "PlatformHost";

    /// <summary>The notice of an environment whose platform host the orchestrator cannot sign in at.</summary>
    internal const string NoticeSource = "platform-key";

    /// <summary>A prepare or commit sends or uploads files of up to 1 GB, which the host checks on the way.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(30);

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, PlatformHostEndpoint host, string environment, string path, HttpContent? content, CancellationToken ct)
    {
        if (host.Key is null)
            throw Refused(environment, PlatformHost.MissingKey(environment));

        using var request = new HttpRequestMessage(method, host.Url.TrimEnd('/') + path) { Content = content };
        request.Headers.Add(PlatformHost.KeyHeader, host.Key);

        var response = await httpClientFactory.CreateClient(HttpClientName).SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            throw Refused(environment, PlatformHost.RefusedKey(environment));
        }

        notices.Set(environment, NoticeSource, null);
        return response;
    }

    private PlatformHostKeyException Refused(string environment, string message)
    {
        notices.Set(environment, NoticeSource, message);
        return new PlatformHostKeyException(message);
    }
}
