// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Options;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <inheritdoc cref="IStackValuesService"/>
public class StackValuesService(
    IStackRepository stackRepository,
    IStackRevisionRepository revisionRepository,
    IFileService fileService,
    IValueProtector protector,
    ICurrentActor actor,
    IOptions<OrchestratorOptions> options)
    : IStackValuesService
{
    /// <inheritdoc/>
    public async Task<Dictionary<string, string>> GetCurrentAsync(Stack stack, CancellationToken ct = default)
    {
        var latest = await revisionRepository.GetLatestAsync(stack.Id, ct);
        if (latest is null) return [];

        var values = new Dictionary<string, string>(latest.Values);
        foreach (var (name, protectedValue) in latest.Secrets)
            values[name] = protector.Unprotect(protectedValue);

        return values;
    }

    /// <inheritdoc/>
    public async Task<Dictionary<string, string>> GetCurrentAsync(string projectName, CancellationToken ct = default)
    {
        var stack = await stackRepository.GetAsync(projectName, ct);
        return stack is null ? [] : await GetCurrentAsync(stack, ct);
    }

    /// <inheritdoc/>
    public async Task<StackValuesView> GetViewAsync(Stack stack, CancellationToken ct = default)
    {
        var latest = await revisionRepository.GetLatestAsync(stack.Id, ct);
        return latest is null ? new StackValuesView([], []) : View(latest);
    }

    /// <inheritdoc/>
    public async Task<StackRevision> RecordAsync(
        Stack stack,
        StackRevisionReason reason,
        IReadOnlyDictionary<string, string> values,
        string? packageVersion = null,
        CancellationToken ct = default)
    {
        var workspacePath = fileService.GetInternalWorkspacePath(stack.DockerProjectName);
        var schema = await fileService.ReadEnvSchemaAsync(workspacePath, ct);
        var secretNames = schema
            .Where(f => f.IsSecret)
            .Select(f => f.Name)
            .ToHashSet(StringComparer.Ordinal);

        var plain = new Dictionary<string, string>();
        var secrets = new Dictionary<string, string>();

        foreach (var (name, value) in values)
        {
            if (!secretNames.Contains(name))
                plain[name] = value;
            else if (!string.IsNullOrEmpty(value))
                secrets[name] = protector.Protect(value);
            // An empty secret clears it.
        }

        // Secrets are write-only: a caller that never saw the value cannot send it back, so a
        // secret it leaves out keeps the stored one.
        var previous = await revisionRepository.GetLatestAsync(stack.Id, ct);
        if (previous is not null)
        {
            foreach (var (name, protectedValue) in previous.Secrets)
            {
                if (secretNames.Contains(name) && !values.ContainsKey(name))
                    secrets[name] = protectedValue;
            }
        }

        // A generated value is created once and then kept, also when a caller sends it empty.
        foreach (var field in schema.Where(f => f.Generate is not null))
        {
            var target = field.IsSecret ? secrets : plain;
            if (!string.IsNullOrEmpty(target.GetValueOrDefault(field.Name))) continue;

            if ((field.IsSecret ? previous?.Secrets : previous?.Values)?.GetValueOrDefault(field.Name) is { Length: > 0 } kept)
                target[field.Name] = kept;
            else
                target[field.Name] = field.IsSecret ? protector.Protect(field.Generate!.Create()) : field.Generate!.Create();
        }

        var revision = new StackRevision
        {
            StackId = stack.Id,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = actor.Name,
            Reason = reason,
            PackageVersion = packageVersion ?? (stack as RegistryStack)?.PackageVersion,
            ComposeChecksum = await fileService.GetComposeChecksumAsync(workspacePath, ct),
            Values = plain,
            Secrets = secrets
        };

        return await revisionRepository.AddAsync(revision, options.Value.RevisionRetention, ct);
    }

    /// <inheritdoc/>
    public Task DiscardAsync(StackRevision revision, CancellationToken ct = default)
        => revisionRepository.DeleteAsync(revision.Id, ct);

    /// <inheritdoc/>
    public Task<List<StackRevision>> ListAsync(Stack stack, CancellationToken ct = default)
        => revisionRepository.ListAsync(stack.Id, ct);

    /// <inheritdoc/>
    public async Task<bool> IsComposeModifiedAsync(Stack stack, CancellationToken ct = default)
    {
        var latest = await revisionRepository.GetLatestAsync(stack.Id, ct);
        if (latest?.ComposeChecksum is null) return false;

        var current = await fileService.GetComposeChecksumAsync(
            fileService.GetInternalWorkspacePath(stack.DockerProjectName), ct);
        return !string.Equals(current, latest.ComposeChecksum, StringComparison.Ordinal);
    }

    /// <summary>What a revision may show to a caller: values in plain text, secrets only by name.</summary>
    public static StackValuesView View(StackRevision revision)
        => new(new Dictionary<string, string>(revision.Values), revision.Secrets.Keys.Order(StringComparer.Ordinal).ToList());
}
