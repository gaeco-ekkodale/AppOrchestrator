// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <summary>Converts between the live operation and its stored record.</summary>
public static class OperationRecordMapper
{
    public static OperationRecord ToRecord(OperationDTO operation, IReadOnlyList<OperationLogLine>? log) => new()
    {
        Id = operation.Id,
        Kind = operation.Kind.ToString(),
        State = operation.State.ToString(),
        ProjectName = operation.ProjectName,
        StackName = operation.StackName,
        RequestedBy = operation.RequestedBy,
        AlsoClaimed = operation.AlsoClaimed.Count > 0 ? JsonSerializer.Serialize(operation.AlsoClaimed) : null,
        Step = operation.Step is { Length: > 500 } step ? step[..500] : operation.Step,
        EnqueuedAt = operation.EnqueuedAt,
        StartedAt = operation.StartedAt,
        FinishedAt = operation.FinishedAt,
        Error = operation.Error,
        ReleasedAt = operation.ReleasedAt,
        Log = log is { Count: > 0 } ? JsonSerializer.Serialize(log) : null
    };

    /// <returns><c>null</c> for a record whose kind or state this version no longer knows.</returns>
    public static OperationDTO? ToDto(OperationRecord record, Guid serverInstanceId)
    {
        if (!Enum.TryParse<OperationKind>(record.Kind, out var kind) ||
            !Enum.TryParse<OperationState>(record.State, out var state))
            return null;

        return new OperationDTO
        {
            Id = record.Id,
            Kind = kind,
            State = state,
            ProjectName = record.ProjectName,
            StackName = record.StackName,
            RequestedBy = record.RequestedBy,
            AlsoClaimed = string.IsNullOrEmpty(record.AlsoClaimed)
                ? []
                : JsonSerializer.Deserialize<List<string>>(record.AlsoClaimed) ?? [],
            Step = record.Step,
            EnqueuedAt = record.EnqueuedAt,
            StartedAt = record.StartedAt,
            FinishedAt = record.FinishedAt,
            Error = record.Error,
            ReleasedAt = record.ReleasedAt,
            Warnings = ReadLog(record).Where(l => l.Stream == OperationLogLine.WarningStream).Select(l => l.Text).ToList(),
            ServerInstanceId = serverInstanceId
        };
    }

    public static IReadOnlyList<OperationLogLine> ReadLog(OperationRecord record)
        => string.IsNullOrEmpty(record.Log)
            ? []
            : JsonSerializer.Deserialize<List<OperationLogLine>>(record.Log) ?? [];
}
