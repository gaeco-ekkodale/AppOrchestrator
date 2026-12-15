// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Tests.Shared.Utils;

public class SharedVariableSetTests
{
    [Fact]
    public void TheSameVariables_InAnotherOrder_AreNotAChange()
        // The settings form sends the whole list back every time. If order counted, opening it
        // and pressing Save would mark every stack in the environment as out of date.
        => Assert.True(SharedVariableSet.AreEquivalent(
            [Var("A", "1"), Var("B", "2")],
            [Var("B", "2"), Var("A", "1")]));

    [Fact]
    public void AChangedValue_IsAChange()
        => Assert.False(SharedVariableSet.AreEquivalent([Var("A", "1")], [Var("A", "2")]));

    [Fact]
    public void AnAddedVariable_IsAChange()
        => Assert.False(SharedVariableSet.AreEquivalent([Var("A", "1")], [Var("A", "1"), Var("B", "2")]));

    [Fact]
    public void ARemovedVariable_IsAChange()
        => Assert.False(SharedVariableSet.AreEquivalent([Var("A", "1"), Var("B", "2")], [Var("A", "1")]));

    [Fact]
    public void ARenamedVariable_IsAChange()
        => Assert.False(SharedVariableSet.AreEquivalent([Var("A", "1")], [Var("B", "1")]));

    [Fact]
    public void CaseInTheName_Matters()
        // DB_HOST and db_host are two different variables to every container that reads them.
        => Assert.False(SharedVariableSet.AreEquivalent([Var("DB_HOST", "db")], [Var("db_host", "db")]));

    [Fact]
    public void ARepeatedName_IsTheSameAsTheLastOneWinning()
        // Which is how a set of environment variables resolves everywhere else.
        => Assert.True(SharedVariableSet.AreEquivalent(
            [Var("A", "1"), Var("A", "2")],
            [Var("A", "2")]));

    [Fact]
    public void TwoEmptySets_AreEquivalent()
        => Assert.True(SharedVariableSet.AreEquivalent([], []));

    private static EnvironmentVariable Var(string name, string value) => new() { Name = name, Value = value };
}
