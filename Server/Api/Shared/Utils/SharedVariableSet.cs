// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

/// <summary>
/// Whether two sets of shared variables mean the same thing.
/// </summary>
public static class SharedVariableSet
{
    /// <summary>
    /// Compares by name and value, ignoring order and duplicates.
    ///
    /// The point of asking is to avoid telling the user their stacks are out of date when
    /// nothing they care about moved. Saving the same list back - which the settings form does
    /// every time someone opens it and presses Save - must not count as a change, or the
    /// redeploy prompt turns into noise that gets clicked away out of habit.
    ///
    /// Names are compared case-sensitively because environment variables are: DB_HOST and
    /// db_host are two different variables to every container that reads them.
    /// </summary>
    public static bool AreEquivalent(
        IEnumerable<EnvironmentVariable> before, IEnumerable<EnvironmentVariable> after)
    {
        var left = ToMap(before);
        var right = ToMap(after);

        return left.Count == right.Count &&
               left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    private static Dictionary<string, (string Value, bool IsSecret)> ToMap(IEnumerable<EnvironmentVariable> variables)
    {
        var map = new Dictionary<string, (string Value, bool IsSecret)>(StringComparer.Ordinal);

        // Last one wins, the same way a dictionary of environment variables resolves anywhere
        // else - so a list that repeats a name is equivalent to one that does not.
        foreach (var variable in variables)
            map[variable.Name] = (variable.Value, variable.IsSecret);

        return map;
    }
}
