// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public class CheckStackValuesRequest
{
    /// <summary>An existing stack to check a change of; leave empty for a new stack.</summary>
    public string? ProjectName { get; set; }

    /// <summary>Registry of a new stack.</summary>
    public Guid? RegistryId { get; set; }

    /// <summary>Package of a new stack.</summary>
    public string? PackageId { get; set; }

    /// <summary>Version to check against; for an existing stack <c>null</c> keeps its version.</summary>
    public string? Version { get; set; }

    /// <summary>Environment the stack runs in, for its shared variables.</summary>
    public string NetworkName { get; set; } = string.Empty;

    /// <summary>The values to check; for an existing stack <c>null</c> keeps its values.</summary>
    public Dictionary<string, string>? EnvConfig { get; set; }
}

public class CheckStackValuesRequestValidator : Validator<CheckStackValuesRequest>
{
    public CheckStackValuesRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x.ProjectName) ||
                       (x.RegistryId is not null && !string.IsNullOrWhiteSpace(x.PackageId) && !string.IsNullOrWhiteSpace(x.Version)))
            .WithMessage("Provide projectName for an existing stack, or registryId, packageId and version for a new one.");
    }
}

public class CheckStackValuesResponse
{
    /// <summary>No value is missing and every value passes the checks of its field.</summary>
    public bool Complete { get; set; }

    /// <summary>Required fields that would stay without a value.</summary>
    public List<string> Missing { get; set; } = [];

    /// <summary>Values that fail the checks of their field (type, options, bounds, length, pattern).</summary>
    public List<InvalidValue> Invalid { get; set; } = [];
}

/// <summary>
/// Tells whether a stack would have every required value and every value passes the checks of
/// its field, without changing anything. The same check runs before every install and update.
/// </summary>
public class CheckStackValues(
    IStackRepository stackRepository,
    IAppRegistryRepository registryRepository,
    IValuesCompletenessCheck completeness)
    : Endpoint<CheckStackValuesRequest, CheckStackValuesResponse>
{
    public override void Configure()
    {
        Post("stacks/check-values");
        Summary(s =>
        {
            s.Summary = "Check that all required values are set and valid.";
            s.Description = "A required field of the package's env schema is filled by a value of the stack, a secret it already has, a shared variable of its environment, the schema's default or a generated value. Values of the stack are checked against the type, options, bounds, length and pattern of their field. Changes nothing.";
            s.Response<CheckStackValuesResponse>(200, "Whether the values are complete and valid, and which are missing or invalid.");
            s.Response(400, "Neither an existing stack nor a package was named.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "The stack or registry does not exist.");
        });
    }

    public override async Task HandleAsync(CheckStackValuesRequest req, CancellationToken ct)
    {
        ValuesCheckResult result;

        if (!string.IsNullOrWhiteSpace(req.ProjectName))
        {
            var stack = await stackRepository.GetAsync(req.ProjectName, ct);
            if (stack is null)
            {
                await Send.NotFoundAsync(ct);
                return;
            }

            var networkName = string.IsNullOrWhiteSpace(req.NetworkName) ? stack.NetworkName ?? "" : req.NetworkName;
            result = await completeness.CheckAsync(stack, req.Version, req.EnvConfig, networkName, ct);
        }
        else
        {
            var registry = await registryRepository.GetByIdAsync(req.RegistryId!.Value, ct);
            if (registry is null)
            {
                await Send.NotFoundAsync(ct);
                return;
            }

            result = await completeness.CheckAsync(
                registry, req.PackageId!, req.Version!, req.EnvConfig ?? [], req.NetworkName, ct);
        }

        await Send.OkAsync(new CheckStackValuesResponse
        {
            Complete = !result.HasProblems,
            Missing = result.Missing.ToList(),
            Invalid = result.Invalid.ToList()
        }, ct);
    }
}
