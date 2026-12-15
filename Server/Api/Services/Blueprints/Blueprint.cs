// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Gaeco.AppOrchestrator.Api.Services.Blueprints;

/// <summary>One package of a blueprint.</summary>
public sealed record BlueprintApp
{
    public required string RegistryUrl { get; init; }
    public required string PackageId { get; init; }
    public required string Version { get; init; }

    /// <summary>Name of the stack; defaults to the package id.</summary>
    public string? StackName { get; init; }

    /// <summary>Values that are not secret. Secrets are given with the run, never in the blueprint.</summary>
    public Dictionary<string, string>? Env { get; init; }

    /// <summary>Protects the stack from deletion.</summary>
    public bool Protected { get; init; }

    public string EffectiveStackName => string.IsNullOrWhiteSpace(StackName) ? PackageId : StackName;
}

/// <summary>Packages that are applied together. Steps run one after the other, packages in a step side by side.</summary>
public sealed record BlueprintStep(IReadOnlyList<BlueprintApp> Apps);

/// <summary>A project: several packages in an environment, in steps.</summary>
public sealed record Blueprint(string Name, string Network, IReadOnlyList<BlueprintStep> Steps)
{
    public IEnumerable<BlueprintApp> Apps => Steps.SelectMany(s => s.Apps);
}

/// <summary>Reads and writes the blueprint file format: v2 with steps, v1 with a flat list of apps.</summary>
public static class BlueprintFormat
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitDefaults | DefaultValuesHandling.OmitNull)
        .Build();

    /// <exception cref="FormatException">The text is not a valid blueprint.</exception>
    public static Blueprint Parse(string yaml)
    {
        Document? document;
        try
        {
            document = Deserializer.Deserialize<Document>(yaml);
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            throw new FormatException($"The blueprint is not valid YAML: {ex.Message}");
        }

        var project = document?.Project ?? throw new FormatException("The blueprint needs a 'project' key.");
        if (string.IsNullOrWhiteSpace(project.Name)) throw new FormatException("The blueprint needs 'project.name'.");
        if (string.IsNullOrWhiteSpace(project.Network)) throw new FormatException("The blueprint needs 'project.network'.");

        var steps = project.Steps is { Count: > 0 }
            ? project.Steps.Select(s => s.Apps ?? []).ToList()
            : project.Apps is { Count: > 0 } apps ? [apps] : throw new FormatException("The blueprint needs 'project.steps' or 'project.apps'.");

        var parsed = steps.Select(step => new BlueprintStep(step.Select(ToApp).ToList())).ToList();

        var duplicate = parsed.SelectMany(s => s.Apps)
            .GroupBy(a => a.EffectiveStackName, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new FormatException($"The stack name '{duplicate.Key}' appears more than once.");

        return new Blueprint(project.Name, project.Network, parsed);
    }

    public static string Write(Blueprint blueprint) => Serializer.Serialize(new Document
    {
        Project = new ProjectNode
        {
            Name = blueprint.Name,
            Network = blueprint.Network,
            Steps = blueprint.Steps.Select(step => new StepNode
            {
                Apps = step.Apps.Select(a => new AppNode
                {
                    RegistryUrl = a.RegistryUrl,
                    PackageId = a.PackageId,
                    Version = a.Version,
                    StackName = a.StackName,
                    Env = a.Env is { Count: > 0 } ? a.Env : null,
                    Protected = a.Protected
                }).ToList()
            }).ToList()
        }
    });

    private static BlueprintApp ToApp(AppNode node)
    {
        if (string.IsNullOrWhiteSpace(node.RegistryUrl) || string.IsNullOrWhiteSpace(node.PackageId) || string.IsNullOrWhiteSpace(node.Version))
            throw new FormatException("Every app needs registryUrl, packageId and version.");

        return new BlueprintApp
        {
            RegistryUrl = node.RegistryUrl,
            PackageId = node.PackageId,
            Version = node.Version,
            StackName = node.StackName,
            Env = node.Env,
            Protected = node.Protected
        };
    }

    private sealed class Document
    {
        public ProjectNode? Project { get; set; }
    }

    private sealed class ProjectNode
    {
        public string? Name { get; set; }
        public string? Network { get; set; }
        public List<StepNode>? Steps { get; set; }
        public List<AppNode>? Apps { get; set; }
    }

    private sealed class StepNode
    {
        public List<AppNode>? Apps { get; set; }
    }

    private sealed class AppNode
    {
        public string? RegistryUrl { get; set; }
        public string? PackageId { get; set; }
        public string? Version { get; set; }
        public string? StackName { get; set; }
        public Dictionary<string, string>? Env { get; set; }
        public bool Protected { get; set; }
    }
}
