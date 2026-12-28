using FluentAssertions;
using NetArchTest.Rules;
using PromptForge.Domain.Common;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class ArchitectureBoundaryTests
{
    [Fact]
    public void Domain_ShouldNotHaveForbiddenDependencies()
    {
        var domainAssembly = typeof(ErrorCodes).Assembly;

        var result = Types.InAssembly(domainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Microsoft.UI",
                "Microsoft.Windows",
                "CommunityToolkit.Mvvm",
                "Microsoft.Data.Sqlite",
                "SQLitePCL",
                "Serilog",
                "System.Net.Http")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "PromptForge.Domain must remain a pure .NET 10 library with zero UI, MVVM, SQLite, Serilog, or HTTP dependencies.");
    }
}
