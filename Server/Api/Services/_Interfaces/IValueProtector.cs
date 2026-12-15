// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces;

/// <summary>
/// Encrypts secret values for storage. The keys live under <c>{RootPath}/dp-keys</c>; without
/// them nothing stored this way can be read again, so they belong to every backup of the
/// orchestrator itself.
/// </summary>
public interface IValueProtector
{
    string Protect(string plaintext);

    string Unprotect(string protectedValue);
}
