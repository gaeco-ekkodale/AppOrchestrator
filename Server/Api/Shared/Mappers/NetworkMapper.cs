// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Environments;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Shared.Mappers;

public sealed class NetworkMapper : ResponseMapper<NetworkDTO, Network>
{
    public override NetworkDTO FromEntity(Network e) => new()
    {
        Name = e.Name,
        CreatedAt = e.CreatedAt,
        UpdatedAt = e.UpdatedAt,
        EnvironmentVariables = e.EnvironmentVariables.Select(ev => new EnvironmentVariableDTO
        {
            Name = ev.Name,
            Value = ev.IsSecret ? string.Empty : ev.Value,
            IsSecret = ev.IsSecret
        }).ToList(),
        AllowedVersionSuffixes = e.AllowedVersionSuffixes.Select(s => s.Suffix).ToList(),
        AllowPreReleases = e.AllowPreReleases,
        RequireFixedImageTags = e.RequireFixedImageTags,
        AllowDowngrade = e.AllowDowngrade,
        BackupInterval = e.BackupInterval,
        BackupTimeUtc = e.BackupTimeUtc,
        Stacks = e.Stacks.Select(s => new NetworkStackSummary
        {
            StackName = s.StackName,
            DockerProjectName = s.DockerProjectName
        }).ToList()
    };

    /// <summary>The environment with the problems reported for it right now.</summary>
    public static NetworkDTO WithNotices(NetworkDTO dto, IEnvironmentNotices notices)
    {
        dto.Notices = notices.For(dto.Name)
            .Select(n => new EnvironmentNoticeDTO { Source = n.Source, Message = n.Message, Since = n.Since })
            .ToList();
        return dto;
    }
}
