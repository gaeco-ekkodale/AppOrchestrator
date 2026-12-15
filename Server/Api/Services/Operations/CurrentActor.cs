// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <inheritdoc cref="ICurrentActor"/>
public sealed class CurrentActor(IHttpContextAccessor httpContextAccessor) : ICurrentActor
{
    private bool _overridden;
    private string? _name;

    public string? Name => _overridden ? _name : httpContextAccessor.HttpContext?.User.Identity?.Name;

    public void ActAs(string? name)
    {
        _name = name;
        _overridden = true;
    }
}
