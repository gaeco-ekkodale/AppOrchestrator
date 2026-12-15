// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;

namespace Gaeco.AppOrchestrator.Module.Platform;

/// <summary>Turns an error response of the platform host into a line a user can read.</summary>
public static class PlatformHostMessages
{
    private static readonly string[] MessageProperties = ["error", "detail", "message", "title"];

    public static string From(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return "(no details)";

        var raw = body.Trim();

        try
        {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.String)
                return root.GetString() ?? raw;

            if (root.ValueKind != JsonValueKind.Object)
                return raw;

            // FastEndpoints errors: { "errors": { "field": ["message", …], "generalErrors": [...] } }
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                var messages = new List<string>();
                foreach (var property in errors.EnumerateObject())
                {
                    var prefix = property.Name == "generalErrors" ? "" : property.Name + ": ";
                    if (property.Value.ValueKind == JsonValueKind.Array)
                        messages.AddRange(property.Value.EnumerateArray()
                            .Where(v => v.ValueKind == JsonValueKind.String)
                            .Select(v => prefix + v.GetString()));
                    else if (property.Value.ValueKind == JsonValueKind.String)
                        messages.Add(prefix + property.Value.GetString());
                }

                if (messages.Count > 0)
                    return string.Join(" | ", messages);
            }

            foreach (var name in MessageProperties)
            {
                if (root.TryGetProperty(name, out var property)
                    && property.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(property.GetString()))
                    return property.GetString()!;
            }
        }
        catch (JsonException)
        {
            // Not JSON: the raw text is the message.
        }

        return raw;
    }
}
