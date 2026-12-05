namespace RoslynMcp.Core.Tests.Services;

public sealed class SymbolSearchServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Search_MatchesSubstringAndReturnsLocations()
    {
        var sample = await GeometrySample.CreateAsync();

        var results = await sample.Search.SearchAsync("Circ", kind: null, limit: 10, Ct);

        var circle = Assert.Single(results, r => r.Name == "Circle");
        Assert.Equal("class", circle.Kind);
        Assert.Equal("Geometry", circle.Namespace);
        var location = Assert.Single(circle.Locations);
        Assert.Equal(GeometrySample.ShapesPath, location.FilePath);
        Assert.Equal(16, location.Line);
        Assert.Contains(results, r => r.Name == "CircleArea");
    }

    [Fact]
    public async Task Search_FiltersByKind_AndSupportsCamelCaseHumps()
    {
        var sample = await GeometrySample.CreateAsync();

        var classes = await sample.Search.SearchAsync("Circ", kind: "class", limit: 10, Ct);
        var humps = await sample.Search.SearchAsync("AC", kind: null, limit: 10, Ct);

        Assert.Equal(["Circle"], classes.Select(r => r.Name));
        Assert.Contains(humps, r => r.Name == "AreaCalculator");
    }

    [Fact]
    public async Task Search_RespectsLimit()
    {
        var sample = await GeometrySample.CreateAsync();

        var results = await sample.Search.SearchAsync("a", kind: null, limit: 2, Ct);

        Assert.Equal(2, results.Count);
    }
}
