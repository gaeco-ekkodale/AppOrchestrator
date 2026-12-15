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
using System.Collections.Concurrent;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <inheritdoc cref="IOperationRegistry"/>
public sealed class OperationRegistry(
    IOperationEventBus eventBus,
    IOperationJournal journal,
    ILogger<OperationRegistry> logger)
    : IOperationRegistry, IDisposable
{
    /// <summary>How long a successful operation stays readable after it finished.</summary>
    private static readonly TimeSpan SucceededRetention = TimeSpan.FromMinutes(10);

    /// <summary>Failures are kept longer - they are the ones someone comes back to read.</summary>
    private static readonly TimeSpan FailedRetention = TimeSpan.FromMinutes(30);

    /// <summary>Upper bound on tracked operations, so a busy server cannot grow without limit.</summary>
    private const int MaxTracked = 500;

    /// <summary>
    /// Transcript budget per operation, in characters. Oldest lines are dropped once it is
    /// exceeded — the end of a failing deployment is what diagnoses it, the start of a
    /// successful image pull is not.
    ///
    /// Characters, not bytes: .NET holds two bytes per character, so this is the number the
    /// budget can actually be checked against without measuring an encoding on every line.
    /// </summary>
    private const int MaxLogChars = 64 * 1024;

    /// <summary>A single line longer than this is truncated rather than allowed to blow the budget.</summary>
    private const int MaxLineLength = 2000;

    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();

    /// <summary>The claim that makes "one operation per project" atomic.</summary>
    private readonly ConcurrentDictionary<string, Guid> _activeByProject = new(StringComparer.Ordinal);

    public Guid ServerInstanceId { get; } = Guid.NewGuid();

    public OperationReservation Reserve(
        OperationKind kind, string projectName, string? stackName, string? requestedBy = null,
        IReadOnlyCollection<string>? alsoClaims = null)
    {
        var entry = new Entry
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            ProjectName = projectName,
            StackName = stackName,
            RequestedBy = requestedBy,
            AlsoClaimed = (alsoClaims ?? []).Where(p => p != projectName).Distinct(StringComparer.Ordinal).ToList(),
            EnqueuedAt = DateTime.UtcNow
        };

        // The single point at which concurrent requests are serialised. Everything else in
        // this class merely reports on what these lines decided.
        var claimed = new List<string>();
        foreach (var project in entry.ClaimedProjects)
        {
            if (_activeByProject.TryAdd(project, entry.Id))
            {
                claimed.Add(project);
                continue;
            }

            // All or nothing: give back what this reservation already took.
            foreach (var taken in claimed)
                ((ICollection<KeyValuePair<string, Guid>>)_activeByProject).Remove(new(taken, entry.Id));

            // The holder may have finished between the failed add and this read; then there
            // is no conflict left to report and the caller may simply try again.
            var conflictingId = _activeByProject.TryGetValue(project, out var holder) ? holder : (Guid?)null;
            entry.Cts.Dispose();
            return new OperationReservation(null, conflictingId);
        }

        _entries[entry.Id] = entry;
        PruneIfCrowded();

        var accepted = Snapshot(entry, ServerInstanceId);
        eventBus.Publish(accepted);
        journal.Record(accepted);

        return new OperationReservation(accepted, null);
    }

    public void Abandon(Guid id)
    {
        if (!_entries.TryRemove(id, out var entry))
            return;

        lock (entry.Gate)
        {
            entry.State = OperationState.Canceled;
            entry.FinishedAt = DateTime.UtcNow;
            entry.Completed = true;
        }

        Release(entry);
        journal.Record(Snapshot(entry, ServerInstanceId));
        entry.Cts.Dispose();
    }

    public OperationDTO? Get(Guid id) =>
        _entries.TryGetValue(id, out var entry) ? Snapshot(entry, ServerInstanceId) : null;

    public IReadOnlyList<OperationDTO> GetAll() =>
        _entries.Values
            .Select(e => Snapshot(e, ServerInstanceId))
            .OrderByDescending(o => o.EnqueuedAt)
            .ToList();

    public OperationDTO? GetActiveForProject(string projectName) =>
        _activeByProject.TryGetValue(projectName, out var id) ? Get(id) : null;

    public OperationDTO? GetLatestForProject(string projectName)
    {
        // Pick first, snapshot after: snapshotting every candidate takes that entry's lock and
        // allocates a DTO, all but one of which would be thrown away.
        var latest = _entries.Values
            .Where(e => e.ClaimedProjects.Contains(projectName, StringComparer.Ordinal))
            .MaxBy(e => e.EnqueuedAt);

        return latest is null ? null : Snapshot(latest, ServerInstanceId);
    }

    public IReadOnlyDictionary<string, OperationDTO> GetLatestByProject()
    {
        // One pass for every project, because the stack list asks for all of them at once and
        // is polled while anything is in motion. Per-project lookups made that O(stacks × ops).
        var latest = new Dictionary<string, Entry>(StringComparer.Ordinal);

        foreach (var entry in _entries.Values)
        foreach (var project in entry.ClaimedProjects)
        {
            if (!latest.TryGetValue(project, out var best) || entry.EnqueuedAt > best.EnqueuedAt)
                latest[project] = entry;
        }

        return latest.ToDictionary(
            pair => pair.Key, pair => Snapshot(pair.Value, ServerInstanceId), StringComparer.Ordinal);
    }

    public void MarkRunning(Guid id) => Update(id, entry =>
    {
        entry.State = OperationState.Running;
        entry.StartedAt = DateTime.UtcNow;
    });

    public void Report(Guid id, string step) => Update(id, entry => entry.Step = step);

    public void AppendLog(Guid id, string stream, string text)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return;

        OperationLogLine line;

        lock (entry.Gate)
        {
            if (entry.Completed)
                return;

            if (text.Length > MaxLineLength)
                text = text[..MaxLineLength] + "…";

            line = new OperationLogLine
            {
                OperationId = id,
                Index = entry.NextLogIndex++,
                Stream = stream,
                Text = text,
                Timestamp = DateTime.UtcNow
            };

            entry.Log.Enqueue(line);
            entry.LogChars += text.Length;
            if (stream == OperationLogLine.WarningStream)
                entry.Warnings.Add(text);

            while (entry.LogChars > MaxLogChars && entry.Log.Count > 1)
                entry.LogChars -= entry.Log.Dequeue().Text.Length;
        }

        // Published outside the lock so a listener can never stall a running deployment.
        eventBus.PublishLog(line, entry.ProjectName);
    }

    public IReadOnlyList<OperationLogLine> GetLog(Guid id, int afterIndex = -1)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return [];

        lock (entry.Gate)
            return entry.Log.Where(l => l.Index > afterIndex).ToList();
    }

    public void MarkSucceeded(Guid id, StackDTO? result) => Complete(id, entry =>
    {
        entry.State = OperationState.Succeeded;
        entry.Result = result;

        // The transcript of something that worked is never read again - what people come back
        // for is a failure, or the output of a run still in progress. Dropping it here is what
        // keeps hundreds of tracked operations from holding megabytes of image-pull output.
        // Warnings stay: they are why someone comes back to a success.
        var warnings = entry.Log.Where(l => l.Stream == OperationLogLine.WarningStream).ToList();
        entry.Log.Clear();
        foreach (var warning in warnings)
            entry.Log.Enqueue(warning);
        entry.LogChars = warnings.Sum(w => w.Text.Length);
    });

    public void MarkFailed(Guid id, string error) => Complete(id, entry =>
    {
        entry.State = OperationState.Failed;
        entry.Error = error;
    });

    public void MarkCanceled(Guid id) => Complete(id, entry => entry.State = OperationState.Canceled);

    public bool RequestCancel(Guid id)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return false;

        bool queued;
        lock (entry.Gate)
        {
            if (entry.Completed)
                return false;

            entry.CancelRequestedAt ??= DateTime.UtcNow;
            queued = entry.State == OperationState.Queued;
        }

        // Outside the lock: cancelling runs the registered callbacks inline, and those reach
        // back into the handler - which is the last place to be holding this entry's gate.
        entry.Cts.Cancel();

        // Nothing has started yet; the worker skips it when it gets there.
        if (queued)
            MarkCanceled(id);
        else
            Publish(entry);

        return true;
    }

    public bool ForceCancel(Guid id)
    {
        if (!RequestCancel(id))
            return false;

        Complete(id, entry =>
        {
            entry.State = OperationState.Canceled;
            entry.Error = "Aborted without waiting for the operation to stop. Check the stack: what Docker already did stays done.";
        });
        return true;
    }

    public CancellationToken GetCancellationToken(Guid id)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return CancellationToken.None;

        lock (entry.Gate)
        {
            // A finished operation has nothing left to cancel, and its source may be disposed.
            return entry.Completed ? CancellationToken.None : entry.Cts.Token;
        }
    }

    public void Prune(DateTime utcNow)
    {
        foreach (var entry in _entries.Values)
        {
            DateTime? finishedAt;
            OperationState state;

            lock (entry.Gate)
            {
                finishedAt = entry.FinishedAt;
                state = entry.State;
            }

            if (finishedAt is not { } finished || HoldsClaim(entry))
                continue;

            var retention = state == OperationState.Succeeded ? SucceededRetention : FailedRetention;
            if (utcNow - finished < retention)
                continue;

            if (_entries.TryRemove(entry.Id, out _))
                entry.Cts.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var entry in _entries.Values)
            entry.Cts.Dispose();

        _entries.Clear();
    }

    /// <summary>
    /// Evicts the oldest finished operations once the registry outgrows its cap. Unfinished
    /// operations are never evicted - dropping one would orphan its project claim.
    /// </summary>
    private void PruneIfCrowded()
    {
        var excess = _entries.Count - MaxTracked;
        if (excess <= 0)
            return;

        var evictable = _entries.Values
            .Select(e =>
            {
                lock (e.Gate)
                    return (Entry: e, e.FinishedAt);
            })
            .Where(x => x.FinishedAt is not null && !HoldsClaim(x.Entry))
            .OrderBy(x => x.FinishedAt)
            .Take(excess)
            .ToList();

        foreach (var (entry, _) in evictable)
        {
            if (_entries.TryRemove(entry.Id, out _))
                entry.Cts.Dispose();
        }

        if (evictable.Count > 0)
            logger.LogDebug("Evicted {Count} finished operations to stay within the tracking cap.", evictable.Count);
    }

    private void Update(Guid id, Action<Entry> mutate)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return;

        lock (entry.Gate)
        {
            if (entry.Completed)
                return;

            mutate(entry);
        }

        // Published outside the lock: a listener must never be able to stall a mutation.
        Publish(entry);
    }

    private void Publish(Entry entry)
    {
        var snapshot = Snapshot(entry, ServerInstanceId);
        eventBus.Publish(snapshot);
        journal.Record(snapshot);
    }

    private void Complete(Guid id, Action<Entry> mutate)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return;

        List<OperationLogLine>? transcript;

        lock (entry.Gate)
        {
            if (entry.Completed)
                return;

            // Taken before the mutation: a success clears the transcript.
            transcript = entry.Log.ToList();

            mutate(entry);
            entry.FinishedAt = DateTime.UtcNow;
            entry.Completed = true;

            // Kept for what people come back to read: anything that did not succeed, and the
            // warnings of a success.
            if (entry.State == OperationState.Succeeded)
                transcript = entry.Warnings.Count > 0 ? entry.Log.ToList() : null;
        }

        // Free the project as part of completing, so a caller reacting to the terminal state
        // can start the next operation right away - and only then announce it.
        Release(entry);
        var snapshot = Snapshot(entry, ServerInstanceId);
        eventBus.Publish(snapshot);
        journal.Record(snapshot, transcript);
    }

    public void RestoreInterrupted(OperationDTO operation, IReadOnlyList<OperationLogLine> log)
    {
        var entry = new Entry
        {
            Id = operation.Id,
            Kind = operation.Kind,
            ProjectName = operation.ProjectName,
            StackName = operation.StackName,
            RequestedBy = operation.RequestedBy,
            AlsoClaimed = operation.AlsoClaimed,
            EnqueuedAt = operation.EnqueuedAt,
            State = OperationState.Interrupted,
            Step = operation.Step,
            StartedAt = operation.StartedAt,
            FinishedAt = operation.FinishedAt ?? DateTime.UtcNow,
            Error = operation.Error,
            Completed = true
        };

        foreach (var line in log)
        {
            entry.Log.Enqueue(line);
            if (line.Stream == OperationLogLine.WarningStream)
                entry.Warnings.Add(line.Text);
            entry.NextLogIndex = Math.Max(entry.NextLogIndex, line.Index + 1);
        }

        _entries[entry.Id] = entry;

        // Two interrupted operations on one project: the first keeps the lock, and releasing
        // it is enough to free the project.
        foreach (var project in entry.ClaimedProjects)
            _activeByProject.TryAdd(project, entry.Id);
    }

    public ReleaseResult ReleaseInterrupted(Guid id)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return ReleaseResult.NotFound;

        List<OperationLogLine> transcript;

        lock (entry.Gate)
        {
            if (entry.State != OperationState.Interrupted || entry.ReleasedAt is not null)
                return ReleaseResult.NotInterrupted;

            entry.ReleasedAt = DateTime.UtcNow;
            transcript = entry.Log.ToList();
        }

        Release(entry);
        var snapshot = Snapshot(entry, ServerInstanceId);
        eventBus.Publish(snapshot);
        journal.Record(snapshot, transcript);
        return ReleaseResult.Released;
    }

    /// <summary>An interrupted operation keeps its project locked until someone releases it.</summary>
    private static bool HoldsClaim(Entry entry)
    {
        lock (entry.Gate)
            return entry.State == OperationState.Interrupted && entry.ReleasedAt is null;
    }

    /// <summary>
    /// Releases the project claim, but only while this operation still holds it - a later
    /// operation must not lose its claim because an earlier one finished.
    /// </summary>
    private void Release(Entry entry)
    {
        foreach (var project in entry.ClaimedProjects)
            ((ICollection<KeyValuePair<string, Guid>>)_activeByProject).Remove(new(project, entry.Id));
    }

    private static OperationDTO Snapshot(Entry entry, Guid serverInstanceId)
    {
        lock (entry.Gate)
        {
            return new OperationDTO
            {
                Id = entry.Id,
                Kind = entry.Kind,
                State = entry.State,
                ProjectName = entry.ProjectName,
                StackName = entry.StackName,
                Step = entry.Step,
                EnqueuedAt = entry.EnqueuedAt,
                StartedAt = entry.StartedAt,
                FinishedAt = entry.FinishedAt,
                Error = entry.Error,
                RequestedBy = entry.RequestedBy,
                AlsoClaimed = entry.AlsoClaimed.ToList(),
                ReleasedAt = entry.ReleasedAt,
                CancelRequestedAt = entry.CancelRequestedAt,
                Warnings = entry.Warnings.ToList(),
                Result = entry.Result,
                ServerInstanceId = serverInstanceId
            };
        }
    }

    /// <summary>
    /// The mutable state behind an operation. Callers get a snapshot instead of this object,
    /// so nobody can observe it half-updated or mutate it from the outside.
    /// </summary>
    private sealed class Entry
    {
        public readonly object Gate = new();
        public readonly CancellationTokenSource Cts = new();

        public required Guid Id { get; init; }
        public required OperationKind Kind { get; init; }
        public required string ProjectName { get; init; }
        public required string? StackName { get; init; }
        public required DateTime EnqueuedAt { get; init; }
        public string? RequestedBy { get; init; }
        public IReadOnlyList<string> AlsoClaimed { get; init; } = [];
        public DateTime? ReleasedAt { get; set; }
        public DateTime? CancelRequestedAt { get; set; }

        /// <summary>Every project this operation holds: its own and the further ones.</summary>
        public IEnumerable<string> ClaimedProjects => AlsoClaimed.Prepend(ProjectName);

        /// <summary>
        /// The transcript, oldest first. A queue because it is only ever appended to and
        /// trimmed from the front - which a list does by shifting every remaining line.
        /// </summary>
        public Queue<OperationLogLine> Log { get; } = new();

        /// <summary>The warnings of the transcript, also kept when it is trimmed.</summary>
        public List<string> Warnings { get; } = [];

        public int NextLogIndex { get; set; }
        public int LogChars { get; set; }

        public OperationState State { get; set; } = OperationState.Queued;
        public string? Step { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public string? Error { get; set; }
        public StackDTO? Result { get; set; }
        public bool Completed { get; set; }
    }
}
