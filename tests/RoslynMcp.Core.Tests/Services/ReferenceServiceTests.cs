using RoslynMcp.Core.Services;

namespace RoslynMcp.Core.Tests.Services;

public sealed class ReferenceServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FindReferences_ReturnsCallSitesWithLineText()
    {
        var sample = await GeometrySample.CreateAsync();

        var result = Assert.Single(await sample.References.FindReferencesAsync(new SymbolQuery("IShape.Area"), limit: 50, Ct));

        Assert.Equal("Geometry.IShape.Area()", result.Symbol.DisplayName);
        var inCalculator = result.References.Where(r => r.FilePath == GeometrySample.CalculatorPath).ToArray();
        Assert.Contains(inCalculator, r => r.Line == 5 && r.LineText!.Contains("s.Area()", StringComparison.Ordinal));
        Assert.Contains(inCalculator, r => r.Line == 7);
        Assert.Equal(result.References.Count, result.TotalCount);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task FindReferences_TruncatesToLimit()
    {
        var sample = await GeometrySample.CreateAsync();

        var result = Assert.Single(await sample.References.FindReferencesAsync(new SymbolQuery("IShape"), limit: 1, Ct));

        Assert.Single(result.References);
        Assert.True(result.TotalCount > 1);
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task FindImplementations_OfInterface_IncludesIndirectImplementations()
    {
        var sample = await GeometrySample.CreateAsync();

        var result = await sample.References.FindImplementationsAsync(new SymbolQuery("IShape"), Ct);

        Assert.Equal(["Circle", "ShapeBase", "Square"], result.Select(s => s.Name).Order());
    }

    [Fact]
    public async Task FindImplementations_OfAbstractMember_ReturnsOverrides()
    {
        var sample = await GeometrySample.CreateAsync();

        var result = await sample.References.FindImplementationsAsync(new SymbolQuery("ShapeBase.Area"), Ct);

        Assert.Equal(["Geometry.Circle.Area()", "Geometry.Square.Area()"], result.Select(s => s.DisplayName).Order());
    }

    [Fact]
    public async Task FindImplementations_OfInterfaceMember_IncludesOverridesOfImplementations()
    {
        var sample = await GeometrySample.CreateAsync();

        var result = await sample.References.FindImplementationsAsync(new SymbolQuery("IShape.Area"), Ct);

        Assert.Equal(
            ["Geometry.Circle.Area()", "Geometry.ShapeBase.Area()", "Geometry.Square.Area()"],
            result.Select(s => s.DisplayName).Order());
    }

    [Fact]
    public async Task FindCallers_MapsLambdasToContainingMember_AndFlagsIndirectCallers()
    {
        var sample = await GeometrySample.CreateAsync();

        var callers = await sample.References.FindCallersAsync(new SymbolQuery("IShape.Area"), limit: 50, Ct);

        Assert.Equal(["Largest", "Total"], callers.Where(c => c.IsDirect).Select(c => c.Caller.Name).Order());
        Assert.Contains(callers, c => c.Caller.Name == "CircleArea" && !c.IsDirect);
        Assert.All(callers, c => Assert.NotEmpty(c.CallSites));
    }

    [Fact]
    public async Task GetTypeHierarchy_ReturnsBasesInterfacesAndDerivedTypes()
    {
        var sample = await GeometrySample.CreateAsync();

        var circle = await sample.References.GetTypeHierarchyAsync(new SymbolQuery("Circle"), Ct);
        var shapeBase = await sample.References.GetTypeHierarchyAsync(new SymbolQuery("ShapeBase"), Ct);

        Assert.Equal(["ShapeBase"], circle.BaseTypes.Select(t => t.Name));
        Assert.Equal(["IShape"], circle.Interfaces.Select(t => t.Name));
        Assert.Empty(circle.DerivedTypes);
        Assert.Equal(["Circle", "Square"], shapeBase.DerivedTypes.Select(t => t.Name).Order());
    }
}
