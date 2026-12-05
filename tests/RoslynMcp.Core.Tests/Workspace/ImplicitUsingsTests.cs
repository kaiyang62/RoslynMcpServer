using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Workspace;

public sealed class ImplicitUsingsTests
{
    private static ProjectDefinition Project(string? sdk, bool implicitUsings, params UsingDirective[] usings) => new()
    {
        FilePath = "/p/P.csproj",
        Style = sdk is null ? ProjectStyle.Legacy : ProjectStyle.Sdk,
        Sdk = sdk,
        AssemblyName = "P",
        TargetFrameworks = [TargetFramework.Parse("net8.0")],
        ImplicitUsings = implicitUsings,
        Usings = usings,
    };

    [Fact]
    public void Generate_ForSdkProject_IncludesDefaultAndExplicitUsings()
    {
        var source = ImplicitUsings.Generate(Project("Microsoft.NET.Sdk", true, new UsingDirective("System.Text.Json.JsonSerializer", "Json"), new UsingDirective("System.Math", IsStatic: true)));

        Assert.NotNull(source);
        Assert.Contains("global using global::System.Linq;", source, StringComparison.Ordinal);
        Assert.Contains("global using Json = global::System.Text.Json.JsonSerializer;", source, StringComparison.Ordinal);
        Assert.Contains("global using static global::System.Math;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Generate_ForWebSdk_IncludesAspNetCoreNamespaces()
    {
        var source = ImplicitUsings.Generate(Project("Microsoft.NET.Sdk.Web", true));

        Assert.Contains("global using global::Microsoft.AspNetCore.Builder;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Generate_WhenDisabledAndNoExplicitUsings_ReturnsNull()
    {
        Assert.Null(ImplicitUsings.Generate(Project("Microsoft.NET.Sdk", false)));
        Assert.Null(ImplicitUsings.Generate(Project(null, false)));
    }
}
