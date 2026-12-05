using RoslynMcp.Core.Services;

namespace RoslynMcp.Core.Tests.Services;

public sealed class SymbolNavigationServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetSymbolInfo_IncludesDocumentationModifiersAndBaseTypes()
    {
        var sample = await GeometrySample.CreateAsync();

        var shape = Assert.Single(await sample.Navigation.GetSymbolInfoAsync(new SymbolQuery("IShape"), Ct));
        var circle = Assert.Single(await sample.Navigation.GetSymbolInfoAsync(new SymbolQuery("Circle"), Ct));

        Assert.Equal("interface", shape.Symbol.Kind);
        Assert.Equal("A two dimensional shape.", shape.Documentation);
        Assert.Equal("public", circle.Accessibility);
        Assert.Contains("sealed", circle.Modifiers);
        Assert.Contains("Geometry.ShapeBase", circle.BaseTypes);
        Assert.Contains("Geometry.IShape", circle.BaseTypes);
    }

    [Fact]
    public async Task GetSymbolInfo_ForFrameworkType_ReportsMetadataOrigin()
    {
        var sample = await GeometrySample.CreateAsync();

        var info = Assert.Single(await sample.Navigation.GetSymbolInfoAsync(new SymbolQuery("System.Math"), Ct));

        Assert.True(info.Symbol.IsFromMetadata);
        Assert.Empty(info.Symbol.Locations);
        Assert.NotNull(info.Symbol.Assembly);
    }

    [Fact]
    public async Task GetSymbolSource_ReturnsOnlyTheDeclaration()
    {
        var sample = await GeometrySample.CreateAsync();

        var source = Assert.Single(await sample.Navigation.GetSymbolSourceAsync(new SymbolQuery("Square.Describe"), Ct));

        Assert.Equal("public override string Describe() => \"Square\";", source.Text);
        Assert.Equal(GeometrySample.ShapesPath, source.FilePath);
        Assert.Equal(27, source.StartLine);
        Assert.Equal(27, source.EndLine);
    }

    [Fact]
    public async Task GetSymbolSource_ForPartialType_ReturnsEveryPart()
    {
        var sample = await GeometrySample.CreateAsync(
            ("Part1.cs", "namespace Geometry; public partial class Split { public int A; }"),
            ("Part2.cs", "namespace Geometry; public partial class Split { public int B; }"));

        var parts = await sample.Navigation.GetSymbolSourceAsync(new SymbolQuery("Split"), Ct);

        Assert.Equal(2, parts.Count);
    }
}
