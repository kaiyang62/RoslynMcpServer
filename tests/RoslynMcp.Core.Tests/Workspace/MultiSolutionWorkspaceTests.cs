using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;
using RoslynMcp.Core.Tests.ProjectSystem;

namespace RoslynMcp.Core.Tests.Workspace;

public sealed class MultiSolutionWorkspaceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] s_bothSolutions = [InMemoryFileSystem.PathOf("RepoA/RepoA.sln"), InMemoryFileSystem.PathOf("RepoB/RepoB.sln")];

    [Fact]
    public async Task LoadSeveralSolutions_FindReferencesCrossesSolutions()
    {
        var manager = TestWorkspaces.CreateManager(MultiSolutionGraphTests.TwoRepositories());

        var summary = await manager.LoadAsync(s_bothSolutions, Ct);
        var references = await new ReferenceService(manager, new SymbolResolver()).FindReferencesAsync(new SymbolQuery("Formatter.Width"), 100, Ct);

        Assert.Equal(s_bothSolutions, summary.Paths);
        Assert.Equal(["RepoB.sln"], summary.Projects.Single(p => p.Name == "Shared.Library").Solutions);
        Assert.Contains(Assert.Single(references).References, r => r.FilePath == InMemoryFileSystem.PathOf("RepoA/AppA/Program.cs"));
    }

    [Fact]
    public async Task AddSolution_ExtendsTheLoadedWorkspace_WithoutDuplicates()
    {
        var manager = TestWorkspaces.CreateManager(MultiSolutionGraphTests.TwoRepositories());
        await manager.LoadAsync(InMemoryFileSystem.PathOf("RepoA/RepoA.sln"), Ct);

        var summary = await manager.AddAsync(InMemoryFileSystem.PathOf("RepoB/RepoB.sln"), Ct);
        var again = await manager.AddAsync(InMemoryFileSystem.PathOf("RepoB/RepoB.sln"), Ct);

        Assert.Equal(s_bothSolutions, summary.Paths);
        Assert.Equal(3, again.Projects.Count);
        Assert.Contains(summary.Projects, p => p.Name == "Shared.Library" && p.IsInSolution);
    }

    [Fact]
    public async Task AddSolution_BeforeAnyQuery_KeepsTheStartupSolution()
    {
        var manager = TestWorkspaces.CreateManager(
            MultiSolutionGraphTests.TwoRepositories(),
            new RoslynMcp.Core.Workspace.WorkspaceManagerOptions { InitialPath = s_bothSolutions[0] });

        var summary = await manager.AddAsync(s_bothSolutions[1], Ct);

        Assert.Equal(s_bothSolutions, summary.Paths);
    }

    [Fact]
    public async Task InitialPath_CanListSeveralSolutions()
    {
        var manager = TestWorkspaces.CreateManager(
            MultiSolutionGraphTests.TwoRepositories(),
            new RoslynMcp.Core.Workspace.WorkspaceManagerOptions { InitialPath = string.Join(';', s_bothSolutions) });

        var solution = await manager.GetSolutionAsync(Ct);

        Assert.Equal(3, solution.Projects.Count());
    }
}
