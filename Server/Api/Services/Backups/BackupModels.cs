// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json.Serialization;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>What caused a backup. Retention is counted per reason.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BackupReason
{
    Manual,
    Scheduled,
    BeforeUpdate,
    BeforeRestore,
    Imported
}

/// <summary>How much of a backup a restore puts back.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RestoreMode
{
    /// <summary>Workspace, values and data: the stack runs as it did then, package version included.</summary>
    Full,

    /// <summary>Only the data; compose file, values and version stay as they are now.</summary>
    DataOnly
}

/// <summary>A shared variable of an environment as a set keeps it: secrets only by name.</summary>
public sealed record BackupSetVariable(string Name, string? Value, bool IsSecret);

/// <summary>One stack of an environment backup, in the order it is started.</summary>
public sealed record BackupSetMember(string ProjectName, string StackName, string BackupId, int Order);

/// <summary>
/// An environment backup: every stack backed up at the same moment, plus what it takes to
/// create the environment anew.
/// </summary>
public sealed record BackupSetManifest
{
    public const int CurrentFormat = 1;
    public const string FileName = "set.json";

    public int FormatVersion { get; init; } = CurrentFormat;
    public required string Id { get; init; }
    public required DateTime CreatedAt { get; init; }
    public string? CreatedBy { get; init; }
    public required BackupReason Reason { get; init; }
    public required string NetworkName { get; init; }
    public required IReadOnlyList<BackupSetVariable> SharedVariables { get; init; }
    public required IReadOnlyList<string> AllowedVersionSuffixes { get; init; }
    public required IReadOnlyList<BackupSetMember> Members { get; init; }
}

/// <summary>One data folder under <c>volumes/</c>, stored as a TAR.</summary>
public sealed record BackupDataEntry(string Name, long Size, string Sha256);

/// <summary>
/// The description of one stack backup, written last: a backup directory without it is
/// incomplete and is cleaned up.
/// </summary>
public sealed record BackupManifest
{
    public const int CurrentFormat = 1;

    public int FormatVersion { get; init; } = CurrentFormat;
    public required string Id { get; init; }
    public required DateTime CreatedAt { get; init; }
    public string? CreatedBy { get; init; }
    public required BackupReason Reason { get; init; }

    public required string ProjectName { get; init; }
    public required string StackName { get; init; }

    /// <summary><c>Registry</c> or <c>Custom</c>.</summary>
    public required string Kind { get; init; }

    public string? NetworkName { get; init; }
    public string? RegistryUrl { get; init; }
    public string? PackageId { get; init; }
    public string? PackageVersion { get; init; }
    public int? RevisionNumber { get; init; }

    public required IReadOnlyList<BackupDataEntry> Data { get; init; }
    public required string ValuesSha256 { get; init; }

    /// <summary>Secrets the stack had. Their values are not in the backup.</summary>
    public required IReadOnlyList<string> SecretNames { get; init; }

    /// <summary>Shared variables of the environment the compose file uses. Only their names.</summary>
    public required IReadOnlyList<string> SharedVariableNames { get; init; }

    /// <summary>Mounts of the compose file that are not under <c>volumes/</c> and therefore not in the backup.</summary>
    public required IReadOnlyList<string> NotBackedUp { get; init; }

    /// <summary>The environment backup this one belongs to, if any.</summary>
    public string? SetId { get; init; }
}
