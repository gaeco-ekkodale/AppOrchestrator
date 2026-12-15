// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.RegularExpressions;
using YamlDotNet.Serialization;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <summary>
/// Sets per-service variables from lifecycle hooks without writing their values to disk.
///
/// The override file holds only <c>${…}</c> references; the values go into the process
/// environment of <c>docker compose</c>, which resolves them into the containers.
/// </summary>
public static partial class ComposeOverride
{
    public const string FileName = "docker-compose.hooks.yml";

    private const string ReferencePrefix = "ORCHESTRATOR_HOOK_";

    /// <param name="variables">Per service the variables to set.</param>
    /// <param name="services">The services the compose file defines; others are left out.</param>
    /// <returns>
    /// The override file, <c>null</c> when there is nothing to set, and the process environment
    /// that resolves its references.
    /// </returns>
    public static (string? Yaml, Dictionary<string, string> Environment) Build(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> variables,
        IReadOnlyCollection<string> services)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        var definition = new SortedDictionary<string, object>(StringComparer.Ordinal);

        foreach (var (service, values) in variables.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            if (!services.Contains(service) || values.Count == 0)
                continue;

            var references = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in values.OrderBy(v => v.Key, StringComparer.Ordinal))
            {
                if (!VariableName().IsMatch(name))
                    throw new InvalidOperationException($"'{name}' for service '{service}' is not a valid variable name.");

                var reference = ReferencePrefix + (environment.Count + 1);
                environment[reference] = value;
                references[name] = "${" + reference + "}";
            }

            definition[service] = new Dictionary<string, object> { ["environment"] = references };
        }

        if (definition.Count == 0)
            return (null, environment);

        var yaml = "# Written by the orchestrator before every compose run. Values come from the process environment.\n"
            + new SerializerBuilder().Build().Serialize(new Dictionary<string, object> { ["services"] = definition });
        return (yaml, environment);
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex VariableName();
}
