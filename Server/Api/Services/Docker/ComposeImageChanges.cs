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
using YamlDotNet.RepresentationModel;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <summary>
/// Image changes between two compose files that need the operator's attention before an
/// update: a new major version of an image whose service keeps data in a volume. A database
/// usually does not start on the data directory of an older major version.
/// </summary>
public static partial class ComposeImageChanges
{
    /// <returns>One message per service whose image changes its major version and that has volumes.</returns>
    public static IReadOnlyList<string> MajorVersionChangesWithData(string? previousCompose, string nextCompose)
    {
        if (string.IsNullOrWhiteSpace(previousCompose))
            return [];

        var before = Services(previousCompose);
        var after = Services(nextCompose);
        var warnings = new List<string>();

        foreach (var (name, next) in after)
        {
            if (!before.TryGetValue(name, out var previous) || !next.HasVolumes)
                continue;
            if (Split(previous.Image) is not { } old || Split(next.Image) is not { } @new)
                continue;
            if (old.Repository != @new.Repository || old.Major is null || @new.Major is null || old.Major == @new.Major)
                continue;

            warnings.Add(
                $"Service '{name}' changes from {previous.Image} to {next.Image} (major version {old.Major} to {@new.Major}) " +
                "and keeps data in a volume. A database usually does not start on the data of an older major version: " +
                "migrate the data first or start with an empty volume.");
        }

        return warnings;
    }

    private sealed record Service(string? Image, bool HasVolumes);

    private static Dictionary<string, Service> Services(string compose)
    {
        var services = new Dictionary<string, Service>(StringComparer.Ordinal);
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(compose));
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
                return services;
            if (!root.Children.TryGetValue(new YamlScalarNode("services"), out var node) || node is not YamlMappingNode all)
                return services;

            foreach (var (key, value) in all.Children)
            {
                if (key is not YamlScalarNode { Value: { } name } || value is not YamlMappingNode service)
                    continue;

                var image = service.Children.TryGetValue(new YamlScalarNode("image"), out var i) ? (i as YamlScalarNode)?.Value : null;
                var hasVolumes = service.Children.TryGetValue(new YamlScalarNode("volumes"), out var v)
                    && v is YamlSequenceNode { Children.Count: > 0 };
                services[name] = new Service(image, hasVolumes);
            }
        }
        catch (YamlDotNet.Core.YamlException)
        {
            // An unreadable file has no answer here; compose itself reports it.
        }

        return services;
    }

    /// <summary>Repository and major version of <c>registry/name:tag</c>; <c>null</c> for an image named by a variable.</summary>
    private static (string Repository, int? Major)? Split(string? image)
    {
        if (string.IsNullOrWhiteSpace(image) || image.Contains("${", StringComparison.Ordinal))
            return null;

        var withoutDigest = image.Split('@')[0];
        var colon = withoutDigest.LastIndexOf(':');
        var slash = withoutDigest.LastIndexOf('/');
        if (colon < 0 || colon < slash)
            return (withoutDigest, null);

        var match = MajorPattern().Match(withoutDigest[(colon + 1)..]);
        return (withoutDigest[..colon], match.Success ? int.Parse(match.Groups[1].Value) : null);
    }

    [GeneratedRegex(@"^v?(\d+)")]
    private static partial Regex MajorPattern();
}
