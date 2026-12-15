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
using YamlDotNet.RepresentationModel;

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

/// <summary>
/// The rules an environment sets for the versions it accepts. Pure functions, so the same
/// table of cases can be tested here and reused by any tool that wants the same answer.
/// </summary>
public static class VersionRules
{
    /// <summary>The first rule the version breaks, or <c>null</c>.</summary>
    /// <param name="isPreRelease">The registry's flag; <c>null</c> when unknown, which is not checked.</param>
    /// <param name="compose">The package's compose file; <c>null</c> skips the image tag rule.</param>
    /// <param name="currentVersion">The stack's version before an update; <c>null</c> for a new stack.</param>
    public static string? Violation(
        Network network, string version, bool? isPreRelease, string? compose, string? currentVersion)
    {
        if (VersionCheck.DescribeViolation(network, version, network.Name) is { } channel)
            return channel;

        if (!network.AllowPreReleases && isPreRelease == true)
            return $"Version '{version}' is a pre-release, which environment '{network.Name}' does not allow.";

        if (network.RequireFixedImageTags && compose is not null && MovingImages(compose) is { Count: > 0 } moving)
            return $"Environment '{network.Name}' requires fixed image tags; version '{version}' uses {string.Join(", ", moving)}.";

        if (!network.AllowDowngrade && currentVersion is not null && Compare(version, currentVersion) < 0)
            return $"Version '{version}' is older than '{currentVersion}', and environment '{network.Name}' does not allow downgrades.";

        return null;
    }

    /// <summary>Images of a compose file whose tag can change: none, <c>latest*</c>, or a variable.</summary>
    public static IReadOnlyList<string> MovingImages(string compose)
    {
        var moving = new List<string>();
        YamlStream yaml = new();
        try
        {
            yaml.Load(new StringReader(compose));
        }
        catch (YamlDotNet.Core.YamlException)
        {
            return moving;
        }

        if (yaml.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root ||
            !root.Children.TryGetValue(new YamlScalarNode("services"), out var servicesNode) ||
            servicesNode is not YamlMappingNode services)
            return moving;

        foreach (var (name, node) in services.Children)
        {
            if (node is not YamlMappingNode service ||
                !service.Children.TryGetValue(new YamlScalarNode("image"), out var imageNode) ||
                imageNode is not YamlScalarNode { Value: { } image })
                continue;

            if (!HasFixedTag(image))
                moving.Add($"{name}: {image}");
        }

        return moving;
    }

    /// <summary>A digest, or a tag that is neither <c>latest*</c> nor taken from a variable.</summary>
    public static bool HasFixedTag(string image)
    {
        if (image.Contains('@')) return true;

        // The tag is after the last colon that comes after the last slash; a colon before it
        // belongs to a registry port.
        var lastSlash = image.LastIndexOf('/');
        var colon = image.IndexOf(':', lastSlash + 1);
        if (colon < 0) return false;

        var tag = image[(colon + 1)..];
        return tag.Length > 0 && !tag.Contains('$') && !tag.StartsWith("latest", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Semantic version precedence (SemVer 2.0.0, section 11): numbers part by part, then the
    /// pre-release identifier by identifier; a version without pre-release comes after the
    /// same version with one. Build metadata is ignored.
    /// </summary>
    public static int Compare(string a, string b)
    {
        var (coreA, preA) = Split(a);
        var (coreB, preB) = Split(b);

        for (var i = 0; i < Math.Max(coreA.Length, coreB.Length); i++)
        {
            var x = i < coreA.Length ? coreA[i] : 0;
            var y = i < coreB.Length ? coreB[i] : 0;
            if (x != y) return x.CompareTo(y);
        }

        if (preA == preB) return 0;
        if (preA is null) return 1;
        if (preB is null) return -1;
        return ComparePreRelease(preA, preB);
    }

    /// <summary>The part between the first <c>-</c> and any <c>+</c>; <c>null</c> for a final version.</summary>
    public static string? PreRelease(string version) => Split(version).PreRelease;

    private static int ComparePreRelease(string a, string b)
    {
        var x = a.Split('.');
        var y = b.Split('.');

        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var xNumeric = IsNumeric(x[i]);
            var yNumeric = IsNumeric(y[i]);
            var order = (xNumeric, yNumeric) switch
            {
                (true, true) => CompareNumeric(x[i], y[i]),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(x[i], y[i]),
            };
            if (order != 0) return Math.Sign(order);
        }

        return x.Length.CompareTo(y.Length);
    }

    private static bool IsNumeric(string identifier)
        => identifier.Length > 0 && identifier.All(char.IsAsciiDigit);

    // As strings, so identifiers beyond the range of a long still order correctly.
    private static int CompareNumeric(string a, string b)
    {
        a = a.TrimStart('0');
        b = b.TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }

    private static (long[] Core, string? PreRelease) Split(string version)
    {
        var plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];

        var dash = version.IndexOf('-');
        var core = dash >= 0 ? version[..dash] : version;
        var pre = dash >= 0 ? version[(dash + 1)..] : null;

        return (core.TrimStart('v', 'V').Split('.').Select(p => long.TryParse(p, out var n) ? n : 0).ToArray(), pre);
    }
}
