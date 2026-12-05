using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;

namespace RoslynMcp.Core.Tests.References;

public sealed class FrameworkCompatibilityTests
{
    [Theory]
    [InlineData("net8.0", new[] { "net45", "netstandard2.0", "net6.0", "net9.0" }, "net6.0")]
    [InlineData("net8.0", new[] { "net45", "netstandard2.0" }, "netstandard2.0")]
    [InlineData("net472", new[] { "net45", "net48", "netstandard2.0" }, "net45")]
    [InlineData("net461", new[] { "netstandard2.0", "netstandard1.3" }, "netstandard2.0")]
    [InlineData("netstandard2.0", new[] { "netstandard1.6", "net6.0" }, "netstandard1.6")]
    [InlineData("net8.0", new[] { "net48" }, null)]
    public void SelectBest_PicksNearestCompatibleFramework(string target, string[] candidates, string? expected)
    {
        Assert.Equal(expected, FrameworkCompatibility.SelectBest(TargetFramework.Parse(target), candidates));
    }
}
