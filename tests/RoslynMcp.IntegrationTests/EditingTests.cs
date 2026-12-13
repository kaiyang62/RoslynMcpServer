using System.Globalization;
using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Services;
using RoslynMcp.IntegrationTests.Infrastructure;

namespace RoslynMcp.IntegrationTests;

/// <summary>Edits real files on disk; each test gets its own copy of the sample solution.</summary>
public sealed class EditingTests : IAsyncLifetime
{
    private readonly MixedSolutionFixture _fixture = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => _fixture.InitializeAsync();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private string Read(string relativePath) => File.ReadAllText(_fixture.PathOf(relativePath));

    private async Task AssertNoErrorsAsync()
    {
        var report = await _fixture.Get<IDocumentService>().GetDiagnosticsAsync(new DiagnosticsRequest(MinimumSeverity: "Error"), Ct);
        Assert.True(report.ErrorCount == 0, string.Join(Environment.NewLine, report.Diagnostics.Select(d => $"{d.Id} {d.Location?.FilePath}:{d.Location?.Line} {d.Message}")));
    }

    [Fact]
    public async Task Rename_InLegacyLibrary_ReachesConsumersThatReferenceItsDll()
    {
        var result = await _fixture.Get<IRenameService>().RenameAsync(new SymbolQuery("Calculator.Add"), "Plus", new RenameOptions(), Ct);

        Assert.True(result.Applied);
        Assert.Contains("calculator.Plus(2, 3)", Read("legacy/Legacy.App/Program.cs"), StringComparison.Ordinal);
        Assert.Contains("calculator.Plus(i, i)", Read("legacy/Legacy.App/Reports/ReportBuilder.cs"), StringComparison.Ordinal);
        Assert.Contains("values.Aggregate(0, Plus)", Read("legacy/Legacy.Lib/Calculator.cs"), StringComparison.Ordinal);
        await AssertNoErrorsAsync();
    }

    [Fact]
    public async Task Rename_TypeInSdkProject_RenamesFileAndUsages()
    {
        var result = await _fixture.Get<IRenameService>().RenameAsync(new SymbolQuery("Greeter"), "FriendlyGreeter", new RenameOptions(), Ct);

        Assert.True(result.Applied);
        Assert.True(File.Exists(_fixture.PathOf("src/Modern.Core/Greeting/FriendlyGreeter.cs")));
        Assert.False(File.Exists(_fixture.PathOf("src/Modern.Core/Greeting/Greeter.cs")));
        Assert.Contains("new LoudGreeter(new FriendlyGreeter())", Read("src/Modern.App/Program.cs"), StringComparison.Ordinal);
        await AssertNoErrorsAsync();
    }

    [Fact]
    public async Task Rename_InMultiTargetedSdkProject_UsedFromLegacyProject()
    {
        await _fixture.Get<IRenameService>().RenameAsync(new SymbolQuery("TextUtilities.Shout"), "Exclaim", new RenameOptions(), Ct);

        Assert.Contains("TextUtilities.Exclaim(value.ToString())", Read("legacy/Legacy.Lib/Calculator.cs"), StringComparison.Ordinal);
        await AssertNoErrorsAsync();
    }

    [Fact]
    public async Task CodeAction_ImplementInterface_InSdkProject()
    {
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture; // Roslyn localizes action titles.
        _fixture.WriteFile("src/Modern.Core/Greeting/QuietGreeter.cs", """
            namespace Modern.Core.Greeting;

            public sealed class QuietGreeter : IGreeter
            {
            }
            """);
        var request = new CodeActionRequest(_fixture.PathOf("src/Modern.Core/Greeting/QuietGreeter.cs"), Line: 3, Column: 36);

        var result = await _fixture.Get<ICodeActionService>().ApplyCodeActionAsync(request, "Implement interface", new EditOptions(), Ct);

        Assert.True(result.Applied);
        Assert.Contains("public string Greet(Person person)", Read("src/Modern.Core/Greeting/QuietGreeter.cs"), StringComparison.Ordinal);
        await AssertNoErrorsAsync();
    }

    [Fact]
    public async Task OrganizeUsings_InLegacyFile_RemovesOnlyUnusedOnes()
    {
        const string path = "legacy/Legacy.App/Reports/ReportBuilder.cs";
        _fixture.WriteFile(path, "using System.Text;\n" + Read(path));

        var result = await _fixture.Get<IFormattingService>().OrganizeUsingsAsync(_fixture.PathOf(path), removeUnused: true, new EditOptions(), Ct);

        Assert.True(result.Applied);
        var text = Read(path);
        Assert.DoesNotContain("using System.Text;", text, StringComparison.Ordinal);
        Assert.Contains("using System.Xml.Linq;", text, StringComparison.Ordinal);
        await AssertNoErrorsAsync();
    }
}
