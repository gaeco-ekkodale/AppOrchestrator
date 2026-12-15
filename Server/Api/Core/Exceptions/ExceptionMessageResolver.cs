// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using System.Net;

namespace Gaeco.AppOrchestrator.Api.Core.Exceptions;

/// <summary>
/// Turns an exception into the status code and message the caller sees.
///
/// Shared between the HTTP middleware and the background worker on purpose: a deployment
/// that fails must read the same whether it failed inside the request or in the queue.
/// Without one mapping the two drift, and the same Docker error reaches the user in two
/// different wordings depending on which path ran it.
/// </summary>
public static class ExceptionMessageResolver
{
    /// <summary>
    /// Maps an exception to its HTTP status, its user-facing message, and how loudly it
    /// should be logged.
    /// </summary>
    public static (HttpStatusCode Status, string Message, LogLevel LogLevel) Resolve(Exception exception) =>
        exception switch
        {
            // Docker's own output is the most useful thing we can hand back, so it is the message.
            DockerTimeoutException ex =>
                (HttpStatusCode.GatewayTimeout, ex.UserMessage, LogLevel.Error),

            DockerOperationException ex =>
                (HttpStatusCode.BadGateway, ex.UserMessage, LogLevel.Error),

            DockerResourceNotFoundException ex =>
                (HttpStatusCode.NotFound, ex.Message, LogLevel.Warning),

            DockerUnavailableException ex =>
                (HttpStatusCode.ServiceUnavailable, ex.Message, LogLevel.Error),

            // A module refused the deployment or its result. Something downstream of the stack
            // is the problem, so this reads as a bad gateway, not a server error.
            StackLifecycleBlockingException ex =>
                (HttpStatusCode.BadGateway, ex.UserMessage, LogLevel.Warning),

            HostPathResolutionException ex =>
                (HttpStatusCode.InternalServerError, ex.Message, LogLevel.Error),

            KeyNotFoundException ex =>
                (HttpStatusCode.NotFound, ex.Message, LogLevel.Warning),

            HttpRequestException ex =>
                (HttpStatusCode.BadGateway, ex.Message, LogLevel.Warning),

            ArgumentException ex =>
                (HttpStatusCode.BadRequest, ex.Message, LogLevel.Warning),

            InvalidOperationException ex =>
                (HttpStatusCode.Conflict, ex.Message, LogLevel.Warning),

            _ =>
                (HttpStatusCode.InternalServerError, "An unexpected error occurred.", LogLevel.Error)
        };

    /// <summary>
    /// The user-facing message alone, for callers that have no HTTP status to set.
    /// </summary>
    public static string ToUserMessage(Exception exception) => Resolve(exception).Message;
}
