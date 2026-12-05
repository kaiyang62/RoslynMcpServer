using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.Tests.ProjectSystem;

public sealed class TargetFrameworkTests
{
    [Theory]
    [InlineData("net8.0", TargetFrameworkFamily.NetCore, "8.0")]
    [InlineData("net10.0-windows", TargetFrameworkFamily.NetCore, "10.0")]
    [InlineData("netcoreapp3.1", TargetFrameworkFamily.NetCore, "3.1")]
    [InlineData("netstandard2.0", TargetFrameworkFamily.NetStandard, "2.0")]
    [InlineData("net48", TargetFrameworkFamily.NetFramework, "4.8")]
    [InlineData("net472", TargetFrameworkFamily.NetFramework, "4.7.2")]
    [InlineData("net461", TargetFrameworkFamily.NetFramework, "4.6.1")]
    public void Parse_RecognisesFamilyAndVersion(string moniker, TargetFrameworkFamily family, string version)
    {
        var framework = TargetFramework.Parse(moniker);

        Assert.Equal(family, framework.Family);
        Assert.Equal(Version.Parse(version), framework.Version);
    }

    [Fact]
    public void FromLegacy_BuildsShortMoniker()
    {
        var framework = TargetFramework.FromLegacy(null, "v4.7.2");

        Assert.Equal(TargetFrameworkFamily.NetFramework, framework.Family);
        Assert.Equal("net472", framework.Moniker);
    }

    [Fact]
    public void PreprocessorSymbols_ForModernDotNet_IncludeOrGreaterSymbols()
    {
        var symbols = TargetFramework.Parse("net8.0").GetPreprocessorSymbols();

        Assert.Contains("NET", symbols);
        Assert.Contains("NET8_0", symbols);
        Assert.Contains("NET6_0_OR_GREATER", symbols);
        Assert.Contains("NETCOREAPP", symbols);
        Assert.DoesNotContain("NETFRAMEWORK", symbols);
    }

    [Fact]
    public void PreprocessorSymbols_ForNetFramework_IncludeFrameworkSymbols()
    {
        var symbols = TargetFramework.Parse("net472").GetPreprocessorSymbols();

        Assert.Contains("NETFRAMEWORK", symbols);
        Assert.Contains("NET472", symbols);
        Assert.Contains("NET46_OR_GREATER", symbols);
        Assert.DoesNotContain("NET48", symbols);
    }
}
