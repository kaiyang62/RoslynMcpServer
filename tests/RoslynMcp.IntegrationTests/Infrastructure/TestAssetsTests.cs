using RoslynMcp.Core.References;

namespace RoslynMcp.IntegrationTests.Infrastructure;

public sealed class TestAssetsTests
{
    [Fact]
    public void EmitLibrary_RejectsRuntimeFallback()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"roslyn-mcp-missing-{Guid.NewGuid():N}", "ThirdParty.dll");
        var resolver = new FrameworkReferenceResolver([new RuntimeFallbackFrameworkProvider()]);

        var error = Assert.Throws<InvalidOperationException>(() => TestAssets.EmitLibrary(outputPath, "ThirdParty", "public class Formatter {}", resolver));

        Assert.Contains("net45", error.Message, StringComparison.Ordinal);
        Assert.Contains("Microsoft.NETFramework.ReferenceAssemblies", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(outputPath));
    }
}
