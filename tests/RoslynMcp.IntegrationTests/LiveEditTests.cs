using RoslynMcp.Core.Services;
using RoslynMcp.IntegrationTests.Infrastructure;

namespace RoslynMcp.IntegrationTests;

/// <summary>Each test gets its own copy because it edits files on disk.</summary>
public sealed class LiveEditTests : IAsyncLifetime
{
    private readonly MixedSolutionFixture _fixture = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => _fixture.InitializeAsync();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Diagnostics_ForEditedFile_ReflectEachSaveWithoutABuild()
    {
        var documents = _fixture.Get<IDocumentService>();
        const string greeter = "src/Modern.Core/Greeting/Greeter.cs";
        var path = _fixture.PathOf(greeter);
        var original = await File.ReadAllTextAsync(path, Ct);

        _fixture.WriteFile(greeter, original.Replace("person.Name", "person.FullName", StringComparison.Ordinal));
        var broken = await documents.GetDiagnosticsAsync(new DiagnosticsRequest(FilePath: path), Ct);
        _fixture.WriteFile(greeter, original);
        var fixedAgain = await documents.GetDiagnosticsAsync(new DiagnosticsRequest(FilePath: path), Ct);

        var error = Assert.Single(broken.Diagnostics);
        Assert.Equal(("CS1061", 5), (error.Id, error.Location!.Line));
        Assert.Equal(0, fixedAgain.TotalCount);
    }

    [Fact]
    public async Task NewFileInSdkProject_IsFoundImmediately()
    {
        _fixture.WriteFile("src/Modern.Core/Greeting/PoliteGreeter.cs", """
            namespace Modern.Core.Greeting;

            public sealed class PoliteGreeter : IGreeter
            {
                public string Greet(Person person) => $"Good day, {person.Name}.";
            }
            """);

        var implementations = await _fixture.Get<IReferenceService>().FindImplementationsAsync(new SymbolQuery("IGreeter"), Ct);

        Assert.Contains(implementations, i => i.Name == "PoliteGreeter");
    }

    [Fact]
    public async Task EditedLegacyProjectFile_IsReloaded()
    {
        const string project = "legacy/Legacy.Lib/Legacy.Lib.csproj";
        var content = await File.ReadAllTextAsync(_fixture.PathOf(project), Ct);
        _fixture.WriteFile(project, content.Replace("<Compile Include=\"Calculator.cs\" />", "<Compile Include=\"Calculator.cs\" />\n    <Compile Include=\"Unlisted.cs\" />", StringComparison.Ordinal));

        var results = await _fixture.Get<ISymbolSearchService>().SearchAsync("Unlisted", null, 10, Ct);

        Assert.Single(results);
    }
}
