using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;
using RoslynMcp.IntegrationTests.Infrastructure;

namespace RoslynMcp.IntegrationTests;

public sealed class SolutionLoadingTests(MixedSolutionFixture fixture) : IClassFixture<MixedSolutionFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WorkspaceSummary Summary => fixture.Get<IWorkspaceManager>().Summary!;

    private ProjectSummary Project(string name) => Summary.Projects.Single(p => p.Name == name);

    [Fact]
    public void Load_ReadsSdkAndLegacyProjectsWithTheirFrameworks()
    {
        Assert.Equal(
            ["Legacy.App", "Legacy.Lib", "Legacy.Utils", "Modern.App", "Modern.Core", "Modern.Shared(net8.0)", "Modern.Shared(netstandard2.0)"],
            Summary.Projects.Select(p => p.Name).Order());
        Assert.Equal(("Sdk", "net8.0"), (Project("Modern.Core").Style, Project("Modern.Core").TargetFramework));
        Assert.Equal(["netstandard2.0", "net8.0"], Project("Modern.Shared(net8.0)").TargetFrameworks);
        Assert.Equal(("Legacy", "net472"), (Project("Legacy.Lib").Style, Project("Legacy.Lib").TargetFramework));
        Assert.Equal(("Legacy", "net48"), (Project("Legacy.App").Style, Project("Legacy.App").TargetFramework));
        Assert.Equal("net461", Project("Legacy.Utils").TargetFramework);
    }

    [Fact]
    public void Load_TurnsHintPathDllReferencesIntoProjectReferences_IncludingProjectsOutsideTheSolution()
    {
        Assert.Equal(["Legacy.Lib", "Legacy.Utils"], Project("Legacy.App").ProjectReferences.Order());
        Assert.False(Project("Legacy.Utils").IsInSolution);
        Assert.Equal(["Modern.Shared(netstandard2.0)"], Project("Legacy.Lib").ProjectReferences);
    }

    [Fact]
    public async Task EveryProject_CompilesWithoutErrorsOrWarnings_IncludingSourceGeneratedCode()
    {
        var report = await fixture.Get<IDocumentService>().GetDiagnosticsAsync(new DiagnosticsRequest(MinimumSeverity: "Warning"), Ct);

        Assert.True(report.TotalCount == 0, string.Join(Environment.NewLine, report.Diagnostics.Select(d => $"{d.Id} {d.Location?.FilePath}:{d.Location?.Line} {d.Message}")));
    }

    [Fact]
    public async Task SourceGeneratedMember_ResolvesToItsDeclaration()
    {
        var info = Assert.Single(await fixture.Get<ISymbolNavigationService>().GetSymbolInfoAsync(new SymbolQuery("PersonParser.PersonPattern"), Ct));

        Assert.Equal("System.Text.RegularExpressions.Regex", info.Type);
        Assert.Contains(info.Symbol.Locations, l => l.FilePath == fixture.PathOf("src/Modern.Core/Models/PersonParser.cs"));
    }

    [Fact]
    public async Task LegacyProject_OnlyContainsListedFiles_AndHonoursDebugDefines()
    {
        var search = fixture.Get<ISymbolSearchService>();

        Assert.Empty(await search.SearchAsync("Unlisted", null, 10, Ct));
        Assert.Contains(await search.SearchAsync("Multiply", null, 10, Ct), s => s.ContainingType == "Legacy.Lib.Calculator");
        Assert.Empty(await search.SearchAsync("ReleaseOnly", null, 10, Ct));
    }

    [Fact]
    public async Task MultiTargetedProject_IsAnalysedForEveryFramework()
    {
        var modernOnly = Assert.Single(await fixture.Get<ISymbolSearchService>().SearchAsync("ModernOnly", null, 10, Ct));

        Assert.Equal("Modern.Shared(net8.0)", modernOnly.Project);
    }

    [Fact]
    public async Task XmlSolutionFormat_LoadsTheSameProjects()
    {
        var manager = fixture.Get<IWorkspaceManager>();
        var slnx = await manager.LoadAsync(fixture.PathOf("MixedSolution.slnx"), Ct);
        await manager.LoadAsync(fixture.SolutionPath, Ct);

        Assert.Equal(Summary.Projects.Select(p => p.Name).Order(), slnx.Projects.Select(p => p.Name).Order());
    }
}
