// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <inheritdoc cref="IValuesCompletenessCheck"/>
public class ValuesCompletenessCheck(
    IAppRegistryClient registryClient,
    IAppRegistryRepository registryRepository,
    INetworkRepository networkRepository,
    IFileService fileService,
    IStackValuesService stackValues)
    : IValuesCompletenessCheck
{
    /// <inheritdoc/>
    public async Task<ValuesCheckResult> CheckAsync(
        AppRegistry registry,
        string packageId,
        string version,
        IReadOnlyDictionary<string, string> values,
        string networkName,
        CancellationToken ct = default)
    {
        var schema = EnvSchema.Parse(await registryClient.FetchEnvSchemaAsync(registry, packageId, version, ct));
        return new ValuesCheckResult(
            Missing(schema, values.Where(v => !string.IsNullOrEmpty(v.Value)).Select(v => v.Key),
                await SharedNamesAsync(networkName, ct)),
            Invalid(schema, values));
    }

    /// <inheritdoc/>
    public async Task<ValuesCheckResult> CheckAsync(
        Stack stack,
        string? version,
        IReadOnlyDictionary<string, string>? values,
        string networkName,
        CancellationToken ct = default)
    {
        IReadOnlyList<EnvSchemaField> schema;
        if (version is not null && stack is RegistryStack registryStack)
        {
            var registry = await registryRepository.GetByIdAsync(registryStack.AppRegistryId, ct)
                ?? throw new KeyNotFoundException($"Source registry (id={registryStack.AppRegistryId}) was not found.");
            schema = EnvSchema.Parse(await registryClient.FetchEnvSchemaAsync(registry, registryStack.PackageId, version, ct));
        }
        else
        {
            schema = await fileService.ReadEnvSchemaAsync(fileService.GetInternalWorkspacePath(stack.DockerProjectName), ct);
        }

        var current = await stackValues.GetViewAsync(stack, ct);

        // Values sent replace the plain ones; secrets not sent keep theirs.
        var entered = values ?? current.Values;
        var filled = entered
            .Where(v => !string.IsNullOrEmpty(v.Value))
            .Select(v => v.Key)
            .Concat(current.SecretsSet.Where(name => values is null || !values.ContainsKey(name)));

        return new ValuesCheckResult(
            Missing(schema, filled, await SharedNamesAsync(networkName, ct)),
            Invalid(schema, entered, current.Values));
    }

    /// <summary>The rule itself, without any I/O.</summary>
    public static IReadOnlyList<string> Missing(
        IReadOnlyList<EnvSchemaField> schema,
        IEnumerable<string> filledByStack,
        IEnumerable<string> filledByEnvironment)
    {
        var filled = filledByStack.Concat(filledByEnvironment).ToHashSet(StringComparer.Ordinal);

        return schema
            .Where(field => field.Required && !field.HasDefault && field.Generate is null && !filled.Contains(field.Name))
            .Select(field => field.Name)
            .ToList();
    }

    /// <summary>The non-empty values that fail the checks of their field, without any I/O.</summary>
    /// <param name="stored">Values the stack already has; a generated one it keeps is not checked again.</param>
    public static IReadOnlyList<InvalidValue> Invalid(
        IReadOnlyList<EnvSchemaField> schema,
        IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, string>? stored = null)
    {
        var invalid = new List<InvalidValue>();
        foreach (var field in schema)
        {
            if (!values.TryGetValue(field.Name, out var value) || string.IsNullOrEmpty(value)) continue;
            if (field.Generate is not null && stored?.GetValueOrDefault(field.Name) == value) continue;

            if (EnvValueCheck.Check(field, value) is { } problem)
                invalid.Add(new InvalidValue(field.Name, problem));
        }

        return invalid;
    }

    private async Task<IEnumerable<string>> SharedNamesAsync(string networkName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(networkName)) return [];

        var network = await networkRepository.GetByNameAsync(networkName, ct);
        return network?.EnvironmentVariables
            .Where(v => v.IsSecret || !string.IsNullOrEmpty(v.Value))
            .Select(v => v.Name) ?? [];
    }
}
