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

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

public static class ProjectName
{
    public const string Prefix = "orch";
    public const string Pattern = "^[a-z0-9-]+$";

    private static readonly Regex ProjectNameRegex = new(Pattern, RegexOptions.Compiled);
    private static readonly Regex InvalidSlugCharsRegex = new("[^a-z0-9]+", RegexOptions.Compiled);

    public static bool IsValid(string value) =>
        !string.IsNullOrWhiteSpace(value) && ProjectNameRegex.IsMatch(value);

    public static string EnsureValid(string value, string paramName = "projectName")
    {
        if (!IsValid(value))
            throw new ArgumentException($"Invalid project name '{value}'. Must start with '{Prefix}' and contain only lowercase alphanumeric characters and hyphens.", paramName);

        return value;
    }

    /// <summary>
    /// Derives the Docker project name a stack is deployed under.
    ///
    /// Both halves are required. A stack always belongs to an environment: the name is part of
    /// its identity, the network is what its containers are attached to, and an empty one used
    /// to slip through as a stack that pointed at a network named "" — which never exists.
    /// Refusing it here covers create, clone and update at once, because every one of them
    /// asks this method what the project is called.
    /// </summary>
    /// <summary>
    /// The part of a project name that names the stack, without prefix and environment - kept
    /// when a stack moves to another environment.
    /// </summary>
    public static string SlugOf(string projectName, string? networkName)
    {
        var prefix = $"{Prefix}-{networkName}-";
        return !string.IsNullOrEmpty(networkName) && projectName.StartsWith(prefix, StringComparison.Ordinal)
            ? projectName[prefix.Length..]
            : projectName;
    }

    public static string FromStackName(string stackName, string networkName)
    {
        if (string.IsNullOrWhiteSpace(stackName))
            throw new ArgumentException("Stack name must not be empty.", nameof(stackName));

        if (string.IsNullOrWhiteSpace(networkName))
            throw new ArgumentException(
                "A stack is always deployed into an environment. Provide NetworkName.",
                nameof(networkName));

        var slug = InvalidSlugCharsRegex
            .Replace(stackName.ToLowerInvariant(), "-")
            .Trim('-');

        if (string.IsNullOrWhiteSpace(slug))
            throw new ArgumentException("Stack name must contain at least one alphanumeric character.", nameof(stackName));

        return $"{Prefix}-{networkName}-{slug}";
    }
}