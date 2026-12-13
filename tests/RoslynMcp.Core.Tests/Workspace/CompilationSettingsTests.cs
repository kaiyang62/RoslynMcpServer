using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Workspace;

public sealed class CompilationSettingsTests
{
    private static ProjectDefinition Project(string moniker, string? noWarn = null, string? langVersion = null) => new()
    {
        FilePath = "/p/P.csproj",
        Style = ProjectStyle.Sdk,
        AssemblyName = "P",
        TargetFrameworks = [TargetFramework.Parse(moniker)],
        LangVersion = langVersion,
        Properties = noWarn is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["NoWarn"] = noWarn },
    };

    [Fact]
    public void CompilationOptions_SuppressTheSameDefaultsAsMSBuild_PlusNoWarn()
    {
        var options = CompilationSettings.CreateCompilationOptions(Project("net8.0", noWarn: ";1591,CS0618"));

        Assert.Equal(ReportDiagnostic.Suppress, options.SpecificDiagnosticOptions["CS1701"]);
        Assert.Equal(ReportDiagnostic.Suppress, options.SpecificDiagnosticOptions["CS1702"]);
        Assert.Equal(ReportDiagnostic.Suppress, options.SpecificDiagnosticOptions["CS1591"]);
        Assert.Equal(ReportDiagnostic.Suppress, options.SpecificDiagnosticOptions["CS0618"]);
    }

    [Fact]
    public void ParseOptions_EnableInterceptorsForEnabledGeneratorsAndDeclaredNamespaces()
    {
        var project = Project("net8.0") with
        {
            Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EnableConfigurationBindingGenerator"] = "true",
                ["InterceptorsNamespaces"] = "$(InterceptorsNamespaces);My.Interceptors",
            },
        };

        var features = CompilationSettings.CreateParseOptions(project).Features;

        Assert.Equal(
            ["Microsoft.Extensions.Configuration.Binder.SourceGeneration", "My.Interceptors"],
            features["InterceptorsNamespaces"].Split(';').Order());
    }

    [Fact]
    public void ParseOptions_UseProjectRuntimeAsyncFlagAlongsideInterceptors()
    {
        var project = Project("net11.0") with
        {
            Properties = new Dictionary<string, string>
            {
                ["Features"] = ";runtime-async=on;runtime-async=off",
                ["InterceptorsNamespaces"] = "My.Interceptors",
            },
        };

        var features = CompilationSettings.CreateParseOptions(project).Features;

        Assert.Equal("off", features["runtime-async"]);
        Assert.Equal("My.Interceptors", features["InterceptorsNamespaces"]);
        Assert.False(CompilationSettings.CreateParseOptions(Project("net11.0")).Features.ContainsKey("runtime-async"));
    }

    [Fact]
    public void ParseOptions_WithoutInterceptors_HaveNoFeatureFlag()
    {
        Assert.False(CompilationSettings.CreateParseOptions(Project("net8.0")).Features.ContainsKey("InterceptorsNamespaces"));
    }

    [Theory]
    [InlineData("net48", null, LanguageVersion.CSharp7_3)]
    [InlineData("netstandard2.0", null, LanguageVersion.CSharp7_3)]
    [InlineData("net6.0", null, LanguageVersion.CSharp10)]
    [InlineData("net8.0", null, LanguageVersion.CSharp12)]
    [InlineData("net11.0", null, LanguageVersion.CSharp15)]
    [InlineData("net11.0", "14.0", LanguageVersion.CSharp14)]
    [InlineData("net48", "latest", LanguageVersion.Latest)]
    [InlineData("net48", "10.0", LanguageVersion.CSharp10)]
    public void LanguageVersion_FollowsSdkDefaultsUnlessSet(string moniker, string? langVersion, LanguageVersion expected)
    {
        Assert.Equal(expected, CompilationSettings.ResolveLanguageVersion(Project(moniker, langVersion: langVersion)));
    }
}
