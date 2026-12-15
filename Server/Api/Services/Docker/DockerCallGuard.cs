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
using Docker.DotNet;
using System.Net.Sockets;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <summary>
/// Wraps Docker Engine API calls so the daemon's own error text survives all the way to the
/// client instead of surfacing as a generic 500.
///
/// Without this, a <see cref="DockerApiException"/> such as "port is already allocated"
/// propagates unhandled and the caller is told only "An unexpected error occurred".
/// </summary>
public static class DockerCallGuard
{
    /// <inheritdoc cref="ExecuteAsync{T}"/>
    public static async Task ExecuteAsync(string projectName, string operation, Func<Task> action)
        => await ExecuteAsync(projectName, operation, async () =>
        {
            await action();
            return true;
        });

    /// <summary>
    /// Runs <paramref name="action"/> and translates Docker.DotNet exceptions into the
    /// orchestrator's exception types, preserving Docker's original wording.
    /// </summary>
    /// <param name="projectName">Compose project the call belongs to, used for context in the message.</param>
    /// <param name="operation">Short label of the attempted operation, e.g. <c>start container</c>.</param>
    /// <param name="action">The Docker Engine API call.</param>
    public static async Task<T> ExecuteAsync<T>(string projectName, string operation, Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (DockerContainerNotFoundException ex)
        {
            throw new DockerResourceNotFoundException(Describe(ex), ex);
        }
        catch (DockerImageNotFoundException ex)
        {
            throw new DockerResourceNotFoundException(Describe(ex), ex);
        }
        catch (DockerApiException ex)
        {
            throw new DockerOperationException(projectName, operation, Describe(ex));
        }
        // The daemon is gone rather than unhappy: socket closed, connection reset, request timed out.
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException or TimeoutException)
        {
            throw new DockerUnavailableException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Extracts the human-readable text from a Docker Engine API error.
    /// Public so callers with their own try/catch can produce the same wording.
    /// </summary>
    /// <remarks>
    /// Docker puts the useful text in the JSON response body; <see cref="Exception.Message"/>
    /// often only repeats the status code. Prefer the body, fall back to the message.
    /// </remarks>
    public static string Describe(DockerApiException ex)
    {
        var body = ex.ResponseBody?.Trim();
        if (string.IsNullOrEmpty(body))
            return ex.Message;

        // The body is usually {"message":"..."} — unwrap it so the user does not read JSON.
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("message", out var message) &&
                message.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var text = message.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                    return text.Trim();
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Not JSON — use the raw body below.
        }

        return body;
    }
}
