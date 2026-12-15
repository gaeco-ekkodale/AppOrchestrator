// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using FastEndpoints;
using Microsoft.AspNetCore.Http.Features;
using System.Text;
using System.Text.Json;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Operations;

/// <summary>Query parameters for the operation event stream.</summary>
public class StreamOperationsRequest
{
    /// <summary>One-time ticket from <c>POST operations/stream-ticket</c>.</summary>
    [BindFrom("ticket")]
    public string? Ticket { get; set; }

    /// <summary>Limit the stream to one Docker Compose project.</summary>
    [BindFrom("projectName")]
    public string? ProjectName { get; set; }

    /// <summary>Limit the stream to a single operation.</summary>
    [BindFrom("operationId")]
    public Guid? OperationId { get; set; }

    /// <summary>
    /// Highest event sequence the client already saw. Only needed when the client reconnects
    /// by opening a new <c>EventSource</c> — that loses the browser's own Last-Event-ID
    /// header, and a header cannot be set on an EventSource. The header wins when both are present.
    /// </summary>
    [BindFrom("lastEventId")]
    public long? LastEventId { get; set; }
}

/// <summary>
/// Pushes operation state changes to the browser as Server-Sent Events.
///
/// Anonymous at the framework level and authorised by the ticket instead, because
/// <c>EventSource</c> cannot send an Authorization header.
/// </summary>
public class StreamOperations(
    IStreamTicketStore ticketStore,
    IOperationRegistry registry,
    IOperationEventBus eventBus,
    ILogger<StreamOperations> logger)
    : Endpoint<StreamOperationsRequest>
{
    /// <summary>
    /// Keeps proxies from treating an idle stream as dead. Traefik's default idle timeout is
    /// 180 seconds, so a quiet stream would otherwise be cut roughly every three minutes.
    /// </summary>
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    /// <summary>How long the browser waits before reconnecting, in milliseconds.</summary>
    private const int ClientRetryMilliseconds = 3000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public override void Configure()
    {
        Get("operations/stream");
        AllowAnonymous();
        Description(x => x.Accepts<StreamOperationsRequest>());
        Summary(s =>
        {
            s.Summary = "Stream operation events.";
            s.Description = "Server-Sent Events stream of operation state changes. Requires a ticket from operations/stream-ticket. Sends a hello event on connect, an operation event per state change, a log event per captured output line, and a comment heartbeat every 15 seconds. Reconnects may send Last-Event-ID, or the lastEventId query parameter, to replay what they missed; when the replay cannot be completed the hello event reports resync.";
            s.Response(200, "The event stream.");
            s.Response(401, "The ticket is missing, expired or already used.");
        });
    }

    public override async Task HandleAsync(StreamOperationsRequest req, CancellationToken ct)
    {
        if (!ticketStore.TryRedeem(req.Ticket, out var userName))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var lastEventId = ParseLastEventId(HttpContext.Request.Headers["Last-Event-ID"]) ?? req.LastEventId;

        using var subscription = eventBus.Subscribe(lastEventId);

        PrepareResponse();

        await WriteRetryAsync(ct);
        await WriteHelloAsync(req, subscription.BacklogComplete, ct);

        foreach (var replayed in subscription.Backlog)
        {
            if (Matches(req, replayed))
                await WriteEventAsync(replayed, ct);
        }

        logger.LogDebug("Operation stream opened for {User}.", userName);

        await PumpAsync(req, subscription, ct);
    }

    /// <summary>
    /// Forwards events as they arrive, and a comment heartbeat whenever the stream falls quiet.
    /// </summary>
    private async Task PumpAsync(
        StreamOperationsRequest req, IOperationSubscription subscription, CancellationToken ct)
    {
        await using var events = subscription.ReadAllAsync(ct).GetAsyncEnumerator(ct);
        var pending = events.MoveNextAsync().AsTask();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var idle = Task.Delay(HeartbeatInterval, heartbeat.Token);

                var finished = await Task.WhenAny(pending, idle);

                if (finished != pending)
                {
                    await WriteAsync(": heartbeat\n\n", ct);
                    continue;
                }

                // Stop the timer so its task does not linger until the interval elapses.
                heartbeat.Cancel();

                if (!await pending)
                    break;

                var published = events.Current;
                if (Matches(req, published))
                    await WriteEventAsync(published, ct);

                pending = events.MoveNextAsync().AsTask();
            }
        }
        catch (OperationCanceledException)
        {
            // The client went away, which is the normal way a stream ends.
        }
    }

    /// <summary>
    /// Announces which server the client is talking to, and whether it has to reload state.
    /// </summary>
    private async Task WriteHelloAsync(StreamOperationsRequest req, bool backlogComplete, CancellationToken ct)
    {
        var active = registry.GetAll()
            .Where(o => o.State is OperationState.Queued or OperationState.Running)
            .Where(o => Matches(req, o.Id, o.ProjectName))
            .ToList();

        var hello = new
        {
            serverInstanceId = registry.ServerInstanceId,

            // A restart wipes every operation, so a client that sees a new id must drop the
            // ids it was tracking and read the live stack state instead.
            resync = !backlogComplete,
            activeOperations = active
        };

        await WriteAsync($"event: hello\ndata: {JsonSerializer.Serialize(hello, JsonOptions)}\n\n", ct);
    }

    private Task WriteEventAsync(OperationEvent published, CancellationToken ct) => published switch
    {
        OperationStateEvent state => WriteAsync(
            $"id: {state.Sequence}\nevent: operation\n" +
            $"data: {JsonSerializer.Serialize(state.Operation, JsonOptions)}\n\n",
            ct),

        // No id: log lines are not replayed from the event buffer. A reconnecting client
        // catches up on output through the log endpoint, which numbers lines per operation.
        OperationLogEvent log => WriteAsync(
            $"event: log\ndata: {JsonSerializer.Serialize(log.Line, JsonOptions)}\n\n",
            ct),

        StackStateEvent stack => WriteAsync(
            $"event: stack\ndata: {JsonSerializer.Serialize(new { projectName = stack.ProjectName }, JsonOptions)}\n\n",
            ct),

        _ => Task.CompletedTask
    };

    private Task WriteRetryAsync(CancellationToken ct) =>
        WriteAsync($"retry: {ClientRetryMilliseconds}\n\n", ct);

    private async Task WriteAsync(string payload, CancellationToken ct)
    {
        await HttpContext.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(payload), ct);
        await HttpContext.Response.Body.FlushAsync(ct);
    }

    private void PrepareResponse()
    {
        var response = HttpContext.Response;

        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";

        // Tells nginx-style proxies not to buffer; without it events arrive in batches, or
        // only once the response ends, which makes a working stream look dead.
        response.Headers["X-Accel-Buffering"] = "no";

        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
    }

    private static bool Matches(StreamOperationsRequest req, OperationEvent published) =>
        Matches(req, published.OperationId, published.ProjectName);

    private static bool Matches(StreamOperationsRequest req, Guid? operationId, string projectName)
    {
        // A stream narrowed to one operation gets nothing that has no operation - a stack
        // change Docker made on its own belongs to the stack, not to what we are doing to it.
        if (req.OperationId is { } id && operationId != id)
            return false;

        return string.IsNullOrWhiteSpace(req.ProjectName) || projectName == req.ProjectName;
    }

    private static long? ParseLastEventId(string? header) =>
        long.TryParse(header, out var value) ? value : null;
}
