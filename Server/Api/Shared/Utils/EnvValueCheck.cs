// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

/// <summary>
/// Checks a value against the type and bounds its schema field declares, with the same rules
/// the AppRegistry applies to defaults. Messages never contain the value, which may be a secret.
/// </summary>
public static class EnvValueCheck
{
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);

    private static readonly Regex HostnameRegex = new(
        @"^(?=.{1,253}$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$",
        RegexOptions.Compiled);

    /// <returns>The problem with a non-empty value, or null when it passes.</returns>
    public static string? Check(EnvSchemaField field, string value)
    {
        switch (field.Type)
        {
            case "number":
                if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    return "is not a number";
                if (field.Min is { } min && number < min)
                    return $"must be at least {min.ToString(CultureInfo.InvariantCulture)}";
                if (field.Max is { } max && number > max)
                    return $"must be at most {max.ToString(CultureInfo.InvariantCulture)}";
                return null;

            case "boolean":
                return value is "true" or "false" ? null : "must be true or false";

            case "url":
                return Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
                    ? null
                    : "is not an absolute URL";

            case "hostname":
                return HostnameRegex.IsMatch(value) ? null : "is not a valid hostname";

            case "select":
                return field.Options.Any(o => o.Value == value)
                    ? null
                    : $"must be one of: {string.Join(", ", field.Options.Select(o => o.Value))}";

            default:
                if (field.MinLength is { } minLength && value.Length < minLength)
                    return $"must be at least {minLength} characters long";
                if (field.MaxLength is { } maxLength && value.Length > maxLength)
                    return $"must be at most {maxLength} characters long";
                if (field.Pattern is { } pattern && !MatchesWhole(pattern, value))
                    return field.PatternMessage ?? $"does not match the pattern {pattern}";
                return null;
        }
    }

    private static bool MatchesWhole(string pattern, string value)
    {
        try
        {
            return Regex.IsMatch(value, $"^(?:{pattern})$", RegexOptions.None, PatternTimeout);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            // The registry rejects invalid patterns on upload; one that still slips through is not enforced.
            return true;
        }
    }
}
