// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Cryptography;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

/// <summary>One field of a package's <c>.env.schema.yaml</c>.</summary>
public sealed record EnvSchemaField(
    string Name, string Type, bool Required, string? DefaultValue, bool Secret = false, GenerateSpec? Generate = null)
{
    /// <summary>Fields with <c>secret: true</c> are secrets; <c>type: password</c> (schema v1) still counts.</summary>
    public bool IsSecret => Secret || string.Equals(Type, "password", StringComparison.OrdinalIgnoreCase);

    public bool HasDefault => !string.IsNullOrEmpty(DefaultValue);

    /// <summary>Allowed values of a <c>select</c>.</summary>
    public IReadOnlyList<EnvOption> Options { get; init; } = [];

    public decimal? Min { get; init; }

    public decimal? Max { get; init; }

    public int? MinLength { get; init; }

    public int? MaxLength { get; init; }

    /// <summary>Regular expression the whole value must match.</summary>
    public string? Pattern { get; init; }

    public string? PatternMessage { get; init; }
}

/// <summary>One allowed value of a <c>select</c> field.</summary>
public sealed record EnvOption(string Value, string Label);

/// <summary>How the orchestrator creates a value the stack leaves empty (<c>generate</c>, schema v2).</summary>
public sealed record GenerateSpec(int Length, string Charset)
{
    // Same names and defaults as the AppRegistry, which rejects anything else on upload.
    private static readonly Dictionary<string, string> Alphabets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["alphanumeric"] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789",
        ["hex"] = "0123456789abcdef",
        ["base64url"] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"
    };

    public static GenerateSpec Default => new(32, "alphanumeric");

    /// <summary>A new random value from a cryptographically secure source.</summary>
    public string Create()
        => RandomNumberGenerator.GetString(Alphabets.GetValueOrDefault(Charset, Alphabets["alphanumeric"]), Length);
}

/// <summary>Reads the fields a package's env schema declares.</summary>
public static class EnvSchema
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <returns>The fields; empty for empty or unreadable content.</returns>
    public static IReadOnlyList<EnvSchemaField> Parse(string? yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml))
            return [];

        Document? document;
        try
        {
            document = Deserializer.Deserialize<Document>(yaml);
        }
        catch (YamlDotNet.Core.YamlException)
        {
            // The registry validates schemas on upload; one that still does not parse is
            // treated like a package without schema rather than blocking every deployment.
            return [];
        }

        return (document?.EnvSchema ?? [])
            .Where(f => !string.IsNullOrWhiteSpace(f.Name))
            .Select(ToField)
            .ToList();
    }

    private static EnvSchemaField ToField(Field f)
    {
        var type = f.Type?.Trim() ?? "text";
        var defaultValue = f.Default ?? f.DefaultValue;

        // YAML booleans may be written as True/FALSE; the container always receives true/false.
        if (type == "boolean" && bool.TryParse(defaultValue, out var flag))
            defaultValue = flag ? "true" : "false";

        return new EnvSchemaField(f.Name!, type, f.Required, defaultValue, f.Secret, ToGenerate(f.Generate))
        {
            Options = ToOptions(f.Options),
            Min = f.Min,
            Max = f.Max,
            MinLength = f.MinLength,
            MaxLength = f.MaxLength,
            Pattern = string.IsNullOrEmpty(f.Pattern) ? null : f.Pattern,
            PatternMessage = string.IsNullOrEmpty(f.PatternMessage) ? null : f.PatternMessage
        };
    }

    /// <summary>Each option is a value or <c>{value, label}</c>.</summary>
    private static List<EnvOption> ToOptions(List<object>? nodes)
    {
        var options = new List<EnvOption>();
        foreach (var node in nodes ?? [])
        {
            var option = node switch
            {
                string value when value.Length > 0 => new EnvOption(value, value),
                IDictionary<object, object> entry when entry.TryGetValue("value", out var v) && v?.ToString() is { Length: > 0 } value
                    => new EnvOption(value, entry.TryGetValue("label", out var l) && l?.ToString() is { Length: > 0 } label ? label : value),
                _ => null
            };
            if (option is not null && options.All(o => o.Value != option.Value))
                options.Add(option);
        }

        return options;
    }

    /// <summary><c>generate</c> is <c>true</c>, <c>false</c> or <c>{length, charset}</c>.</summary>
    private static GenerateSpec? ToGenerate(object? node) => node switch
    {
        string flag => bool.TryParse(flag, out var on) && on ? GenerateSpec.Default : null,
        IDictionary<object, object> spec => new GenerateSpec(
            spec.TryGetValue("length", out var length) && int.TryParse(length?.ToString(), out var n) ? n : GenerateSpec.Default.Length,
            spec.TryGetValue("charset", out var charset) && charset is string name ? name : GenerateSpec.Default.Charset),
        _ => null
    };

    private sealed class Document
    {
        public List<Field>? EnvSchema { get; set; }
    }

    private sealed class Field
    {
        public string? Name { get; set; }
        public string? Type { get; set; }
        public bool Required { get; set; }
        public string? Default { get; set; }
        public string? DefaultValue { get; set; }
        public bool Secret { get; set; }
        public object? Generate { get; set; }
        public List<object>? Options { get; set; }
        public decimal? Min { get; set; }
        public decimal? Max { get; set; }
        public int? MinLength { get; set; }
        public int? MaxLength { get; set; }
        public string? Pattern { get; set; }
        public string? PatternMessage { get; set; }
    }
}
