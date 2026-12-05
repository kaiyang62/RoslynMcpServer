using RoslynMcp.Core.Services;
using RoslynMcp.IntegrationTests.Infrastructure;

namespace RoslynMcp.IntegrationTests;

public sealed class NavigationTests(MixedSolutionFixture fixture) : IClassFixture<MixedSolutionFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FindReferences_CrossesHintPathReferencesBetweenLegacyProjects()
    {
        var result = Assert.Single(await fixture.Get<IReferenceService>().FindReferencesAsync(new SymbolQuery("Calculator.Add"), 100, Ct));

        var files = result.References.Select(r => Path.GetFileName(r.FilePath)).Distinct().Order();
        Assert.Equal(["Calculator.cs", "Program.cs", "ReportBuilder.cs"], files);
    }

    [Fact]
    public async Task FindReferences_FromLegacyProjectIntoSdkProject()
    {
        var result = Assert.Single(await fixture.Get<IReferenceService>().FindReferencesAsync(new SymbolQuery("TextUtilities.Shout"), 100, Ct));

        Assert.Contains(result.References, r => r.FilePath == fixture.PathOf("legacy/Legacy.Lib/Calculator.cs"));
    }

    [Fact]
    public async Task GoToDefinition_FromUsageLine_LandsInReferencedLegacyProjectSource()
    {
        var definitions = await fixture.Get<ISymbolNavigationService>().GetDefinitionsAsync(
            new SymbolQuery("Multiply", fixture.PathOf("legacy/Legacy.App/Program.cs"), Line: 14),
            Ct);

        var location = Assert.Single(Assert.Single(definitions).Locations);
        Assert.Equal(fixture.PathOf("legacy/Legacy.Lib/Calculator.cs"), location.FilePath);
    }

    [Fact]
    public async Task FindImplementations_OfInterfaceInSdkProject()
    {
        var implementations = await fixture.Get<IReferenceService>().FindImplementationsAsync(new SymbolQuery("IGreeter"), Ct);

        Assert.Equal(["Greeter", "LoudGreeter"], implementations.Select(i => i.Name).Order());
    }

    [Fact]
    public async Task SymbolInfo_ForThirdPartyHintPathType_ComesFromMetadata()
    {
        var info = Assert.Single(await fixture.Get<ISymbolNavigationService>().GetSymbolInfoAsync(
            new SymbolQuery("Formatter", fixture.PathOf("legacy/Legacy.App/Program.cs"), Line: 16),
            Ct));

        Assert.True(info.Symbol.IsFromMetadata);
        Assert.StartsWith("ThirdParty", info.Symbol.Assembly, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TypeMembers_OfFrameworkTypeUsedByLegacyProject()
    {
        var members = await fixture.Get<ISymbolNavigationService>().GetTypeMembersAsync(new SymbolQuery("System.Xml.Linq.XElement"), includeInherited: false, Ct);

        Assert.Contains(members.Members, m => m.Name == "XElement" && m.Kind == "constructor");
        Assert.Contains(members.Members, m => m.Name == "Attribute");
    }

    [Fact]
    public async Task StackTrace_FromBuildServer_MapsToLegacySource()
    {
        var frames = await fixture.Get<IStackTraceService>().ResolveAsync("""
            System.OverflowException: Arithmetic operation resulted in an overflow.
               at Legacy.Lib.Calculator.Add(Int32 a, Int32 b) in C:\agent\_work\1\s\legacy\Legacy.Lib\Calculator.cs:line 11
               at Legacy.App.Reports.ReportBuilder.<>c__DisplayClass0_0.<Build>b__0(Int32 i)
            """, Ct);

        Assert.Equal(fixture.PathOf("legacy/Legacy.Lib/Calculator.cs"), frames[0].Location!.FilePath);
        Assert.Equal("return a + b;", frames[0].Location!.LineText);
        Assert.Equal("Build", frames[1].Symbol!.Name);
    }

    [Fact]
    public async Task GeneratedCode_IncludesRegexGeneratorOutput()
    {
        var generated = await fixture.Get<ICodeAnalysisService>().GetGeneratedDocumentsAsync("Modern.Core", hintName: null, Ct);

        Assert.Contains(generated.Documents, d => d.Kind == "source generator" && d.Generator!.Contains("Regex", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Outline_OfLegacyFile()
    {
        var outline = await fixture.Get<IDocumentService>().GetOutlineAsync(fixture.PathOf("legacy/Legacy.Lib/Calculator.cs"), Ct);

        var calculator = Assert.Single(Assert.Single(outline.Nodes).Children);
        Assert.Equal(["Add", "Sum", "Describe", "Multiply"], calculator.Children.Select(c => c.Name));
    }
}
