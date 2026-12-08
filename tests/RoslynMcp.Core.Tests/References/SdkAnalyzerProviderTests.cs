using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;
using RoslynMcp.Core.Tests.Fakes;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.References;

public sealed class SdkAnalyzerProviderTests
{
    private const string AnalyzersDir = "dotnet/sdk/10.0.100/Sdks/Microsoft.NET.Sdk/analyzers";

    private static ProjectDefinition Project(string framework, ProjectStyle style = ProjectStyle.Sdk, params (string Key, string Value)[] properties) => new()
    {
        FilePath = "/p/P.csproj",
        Style = style,
        AssemblyName = "P",
        TargetFrameworks = [TargetFramework.Parse(framework)],
        Properties = properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
    };

    private static SdkAnalyzerProvider Provider()
    {
        var fs = new InMemoryFileSystem()
            .Add(AnalyzersDir + "/Microsoft.CodeAnalysis.NetAnalyzers.dll")
            .Add(AnalyzersDir + "/Microsoft.CodeAnalysis.CSharp.NetAnalyzers.dll")
            .Add(AnalyzersDir + "/build/config/analysislevel_8_default.globalconfig")
            .Add(AnalyzersDir + "/build/config/analysislevel_10_default.globalconfig")
            .Add(AnalyzersDir + "/build/config/analysislevel_10_recommended.globalconfig")
            .Add(AnalyzersDir + "/build/config/analysislevel_10_all_warnaserror.globalconfig");
        return new SdkAnalyzerProvider(fs, InMemoryFileSystem.PathOf("dotnet"));
    }

    [Fact]
    public void ModernSdkProject_GetsNetAnalyzers_AndTheRuleSetOfItsFramework()
    {
        var result = Provider().Resolve(Project("net8.0"));

        Assert.Equal(2, result.AnalyzerPaths.Count);
        Assert.Equal("analysislevel_8_default.globalconfig", Path.GetFileName(Assert.Single(result.GlobalConfigPaths)));
    }

    [Theory]
    [InlineData("latest-recommended", null, null, "analysislevel_10_recommended.globalconfig")]
    [InlineData("latest", "AllEnabledByDefault", "true", "analysislevel_10_all_warnaserror.globalconfig")]
    public void AnalysisLevelAndMode_PickTheGlobalConfig(string level, string? mode, string? warnAsError, string expected)
    {
        var properties = new List<(string, string)> { ("AnalysisLevel", level) };
        if (mode is not null)
        {
            properties.Add(("AnalysisMode", mode));
        }

        if (warnAsError is not null)
        {
            properties.Add(("CodeAnalysisTreatWarningsAsErrors", warnAsError));
        }

        var result = Provider().Resolve(Project("net8.0", ProjectStyle.Sdk, [.. properties]));

        Assert.Equal(expected, Path.GetFileName(Assert.Single(result.GlobalConfigPaths)));
    }

    [Fact]
    public void NetFrameworkAndLegacyProjects_GetNoAnalyzers_UnlessEnabled()
    {
        var provider = Provider();

        Assert.Empty(provider.Resolve(Project("net48")).AnalyzerPaths);
        Assert.Empty(provider.Resolve(Project("net8.0", ProjectStyle.Legacy)).AnalyzerPaths);
        Assert.Empty(provider.Resolve(Project("net8.0", ProjectStyle.Sdk, ("EnableNETAnalyzers", "false"))).AnalyzerPaths);
        Assert.Equal(2, provider.Resolve(Project("net48", ProjectStyle.Sdk, ("EnableNETAnalyzers", "true"))).AnalyzerPaths.Count);
    }

    [Fact]
    public void AssemblyInfo_IsGeneratedForSdkProjects_WithInternalsVisibleTo()
    {
        var project = Project("net8.0", ProjectStyle.Sdk, ("Version", "2.1.0-preview"), ("Company", "Contoso \"Ltd\"")) with { InternalsVisibleTo = ["P.Tests"] };

        var source = AssemblyInfo.Generate(project)!;

        Assert.Contains("AssemblyVersionAttribute(\"2.1.0\")", source, StringComparison.Ordinal);
        Assert.Contains("AssemblyInformationalVersionAttribute(\"2.1.0-preview\")", source, StringComparison.Ordinal);
        Assert.Contains("AssemblyCompanyAttribute(\"Contoso \\\"Ltd\\\"\")", source, StringComparison.Ordinal);
        Assert.Contains("InternalsVisibleToAttribute(\"P.Tests\")", source, StringComparison.Ordinal);
        Assert.Null(AssemblyInfo.Generate(Project("net8.0", ProjectStyle.Sdk, ("GenerateAssemblyInfo", "false"))));
        Assert.Null(AssemblyInfo.Generate(Project("net48", ProjectStyle.Legacy)));
    }
}
