using Microsoft.CodeAnalysis;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Core.Tests.Services;

public sealed class SymbolResolverTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<IReadOnlyList<ISymbol>> ResolveAsync(SymbolQuery query)
    {
        var sample = await GeometrySample.CreateAsync();
        var solution = await sample.Manager.GetSolutionAsync(Ct);
        return await sample.Resolver.ResolveAsync(solution, query, Ct);
    }

    [Theory]
    [InlineData("Circle", "Geometry.Circle")]
    [InlineData("Geometry.Circle", "Geometry.Circle")]
    [InlineData("ShapeBase.Area", "Geometry.ShapeBase.Area()")]
    [InlineData("Circle.Radius", "Geometry.Circle.Radius")]
    [InlineData("T:Geometry.Square", "Geometry.Square")]
    [InlineData("M:Geometry.AreaCalculator.CircleArea(System.Double)", "Geometry.AreaCalculator.CircleArea(double)")]
    [InlineData("AreaCalculator.CircleArea(double)", "Geometry.AreaCalculator.CircleArea(double)")]
    public async Task Resolve_ByName_FindsSingleSymbol(string name, string expected)
    {
        var symbols = await ResolveAsync(new SymbolQuery(SymbolName: name));

        Assert.Equal(expected, Assert.Single(symbols).ToDisplayString());
    }

    [Fact]
    public async Task Resolve_AmbiguousName_ReturnsAllMatches()
    {
        var symbols = await ResolveAsync(new SymbolQuery(SymbolName: "Area"));

        Assert.Equal(4, symbols.Count);
    }

    [Fact]
    public async Task Resolve_ByLineAndName_WithoutColumn()
    {
        var symbols = await ResolveAsync(new SymbolQuery(SymbolName: "Circle", FilePath: GeometrySample.CalculatorPath, Line: 9));

        Assert.Equal("Geometry.Circle", Assert.Single(symbols).ToDisplayString());
    }

    [Fact]
    public async Task Resolve_ByLineAndColumn_FindsReferencedSymbol()
    {
        // Line 9: "    public static double CircleArea(double r) => new Circle(r).Area();"
        var line = GeometrySample.Calculator.Split('\n')[8];
        var column = line.IndexOf(".Area", StringComparison.Ordinal) + 2;

        var symbols = await ResolveAsync(new SymbolQuery(FilePath: GeometrySample.CalculatorPath, Line: 9, Column: column));

        Assert.Equal("Geometry.Circle.Area()", Assert.Single(symbols).ToDisplayString());
    }

    [Fact]
    public async Task Resolve_ByLineOnly_PrefersDeclaration()
    {
        var symbols = await ResolveAsync(new SymbolQuery(FilePath: GeometrySample.ShapesPath, Line: 9));

        Assert.Equal("Geometry.ShapeBase", Assert.Single(symbols).ToDisplayString());
    }

    [Fact]
    public async Task Resolve_UnknownName_ThrowsWithSuggestions()
    {
        var error = await Assert.ThrowsAsync<SymbolNotFoundException>(() => ResolveAsync(new SymbolQuery(SymbolName: "Circl")));

        Assert.Contains("Circle", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cirle")]
    [InlineData("Circel")]
    [InlineData("circle.radus")]
    public async Task Resolve_MisspelledName_SuggestsClosestNames(string typo)
    {
        var error = await Assert.ThrowsAsync<SymbolNotFoundException>(() => ResolveAsync(new SymbolQuery(SymbolName: typo)));

        Assert.Contains("Did you mean", error.Message, StringComparison.Ordinal);
        Assert.Contains("Geometry.Circle", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resolve_FileNotInSolution_Throws()
    {
        await Assert.ThrowsAsync<SymbolNotFoundException>(() => ResolveAsync(new SymbolQuery(FilePath: "/nowhere/X.cs", Line: 1)));
    }

    [Fact]
    public async Task Resolve_EmptyQuery_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ResolveAsync(new SymbolQuery()));
    }
}
