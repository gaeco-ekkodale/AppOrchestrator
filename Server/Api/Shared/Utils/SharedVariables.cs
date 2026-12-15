// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

/// <summary>An environment variable as a caller sends it. A secret without value keeps its stored one.</summary>
public sealed record SharedVariableInput(string Name, string? Value, bool IsSecret);

/// <summary>Reads and writes an environment's shared variables, secrets included.</summary>
public static class SharedVariables
{
    /// <summary>All shared variables in plain text, for the compose run.</summary>
    public static Dictionary<string, string> Resolve(Network network, IValueProtector protector)
    {
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var variable in network.EnvironmentVariables)
            resolved[variable.Name] = variable.IsSecret ? protector.Unprotect(variable.Value) : variable.Value;
        return resolved;
    }

    /// <summary>
    /// Builds the stored list from what the caller sent, protecting secrets and keeping the
    /// stored value of a secret sent without one.
    /// </summary>
    /// <returns>The list to store, and whether anything changed in plain text.</returns>
    /// <exception cref="ArgumentException">A new secret was sent without a value.</exception>
    public static (List<EnvironmentVariable> Variables, bool Changed) Apply(
        IReadOnlyList<EnvironmentVariable> existing,
        IEnumerable<SharedVariableInput> input,
        IValueProtector protector)
    {
        var stored = existing
            .GroupBy(v => v.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        var result = new List<EnvironmentVariable>();
        var plainAfter = new List<EnvironmentVariable>();

        foreach (var variable in input)
        {
            if (variable.IsSecret && variable.Value is null)
            {
                if (!stored.TryGetValue(variable.Name, out var kept) || !kept.IsSecret)
                    throw new ArgumentException($"The secret '{variable.Name}' needs a value.");

                result.Add(kept);
                plainAfter.Add(Plain(kept, protector));
                continue;
            }

            var value = variable.Value ?? string.Empty;
            result.Add(new EnvironmentVariable
            {
                Name = variable.Name,
                Value = variable.IsSecret ? protector.Protect(value) : value,
                IsSecret = variable.IsSecret
            });
            plainAfter.Add(new EnvironmentVariable { Name = variable.Name, Value = value, IsSecret = variable.IsSecret });
        }

        var plainBefore = existing.Select(v => Plain(v, protector)).ToList();
        return (result, !SharedVariableSet.AreEquivalent(plainBefore, plainAfter));
    }

    private static EnvironmentVariable Plain(EnvironmentVariable variable, IValueProtector protector) => new()
    {
        Name = variable.Name,
        Value = variable.IsSecret ? protector.Unprotect(variable.Value) : variable.Value,
        IsSecret = variable.IsSecret
    };
}
