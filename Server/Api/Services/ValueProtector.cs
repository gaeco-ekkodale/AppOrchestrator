// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Microsoft.AspNetCore.DataProtection;

namespace Gaeco.AppOrchestrator.Api.Services;

/// <inheritdoc cref="IValueProtector"/>
public class ValueProtector(IDataProtectionProvider provider) : IValueProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("AppOrchestrator.Values.v1");

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string protectedValue) => _protector.Unprotect(protectedValue);
}
