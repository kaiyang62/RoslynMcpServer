using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;
using RoslynMcp.IntegrationTests.Infrastructure;
using RoslynMcp.Server.Hosting;

namespace RoslynMcp.IntegrationTests;

/// <summary>
/// Several solutions in separate repositories: RepoA's legacy app uses RepoB's projects through a ProjectReference
/// and through SharedLib.dll in a shared drop folder that was never built, plus a packages.config package.
/// </summary>
public sealed class MultiRepoTests : IAsyncLifetime
{
    private string _root = string.Empty;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string RepoA => Path.Combine(_root, "RepoA", "RepoA.sln");

    private string RepoB => Path.Combine(_root, "RepoB", "RepoB.slnx");

    public ValueTask InitializeAsync()
    {
        _root = TestAssets.CopyMultiRepo();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        TestAssets.DeleteQuietly(_root);
        return ValueTask.CompletedTask;
    }

    private ServiceProvider Services(string solutions, string? searchRoots = null) =>
        new ServiceCollection()
            .AddRoslynMcpCore(new RoslynMcpOptions { Solution = solutions, SearchRoots = searchRoots, WorkingDirectory = _root })
            .BuildServiceProvider();

    private static async Task AssertNoErrorsAsync(IServiceProvider services)
    {
        var report = await services.GetRequiredService<IDocumentService>().GetDiagnosticsAsync(new DiagnosticsRequest(MinimumSeverity: "Error"), Ct);
        Assert.True(report.ErrorCount == 0, string.Join(Environment.NewLine, report.Diagnostics.Select(d => $"{d.Id} {d.Location?.FilePath}:{d.Location?.Line} {d.Message}")));
    }

    private static async Task<WorkspaceSummary> SummaryAsync(IServiceProvider services)
    {
        var workspace = services.GetRequiredService<IWorkspaceManager>();
        await workspace.GetSolutionAsync(Ct);
        return workspace.Summary!;
    }

    [Fact]
    public async Task BothSolutions_LoadTogether_CompileCleanly_AndReferencesCrossRepositories()
    {
        await using var services = Services($"{RepoA};{RepoB}");

        var summary = await SummaryAsync(services);
        var references = await services.GetRequiredService<IReferenceService>().FindReferencesAsync(new SymbolQuery("Formatter.Format"), 100, Ct);

        Assert.Equal(["AppA", "Core", "Shared.Library"], summary.Projects.Select(p => p.Name).Order());
        Assert.Equal(["RepoB.slnx"], summary.Projects.Single(p => p.Name == "Shared.Library").Solutions);
        Assert.Equal(["Core", "Shared.Library"], summary.Projects.Single(p => p.Name == "AppA").ProjectReferences.Order());
        Assert.Contains(Assert.Single(references).References, r => r.FilePath == Path.Combine(_root, "RepoA", "AppA", "Program.cs"));
        await AssertNoErrorsAsync(services);
    }

    [Fact]
    public async Task OneSolution_WithSearchRoots_PullsInTheProjectBehindTheDropFolderDll()
    {
        await using var services = Services(RepoA, searchRoots: _root);

        var summary = await SummaryAsync(services);

        var shared = summary.Projects.Single(p => p.Name == "Shared.Library");
        Assert.False(shared.IsInSolution);
        Assert.Contains("Shared.Library", summary.Projects.Single(p => p.Name == "AppA").ProjectReferences);
        await AssertNoErrorsAsync(services);
    }

    [Fact]
    public async Task OneSolution_WithoutSearchRoots_ReportsTheUnresolvedDll()
    {
        await using var services = Services(RepoA);

        var summary = await SummaryAsync(services);

        Assert.DoesNotContain(summary.Projects, p => p.Name == "Shared.Library");
        Assert.Contains(summary.Warnings, w => w.Contains("SharedLib", StringComparison.Ordinal) && w.Contains("Drops", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rename_InOneRepository_UpdatesTheOther()
    {
        await using var services = Services($"{RepoA};{RepoB}");

        var result = await services.GetRequiredService<IRenameService>().RenameAsync(new SymbolQuery("Clock.Now"), "Current", new RenameOptions(), Ct);

        Assert.True(result.Applied);
        Assert.Contains("Clock.Current()", await File.ReadAllTextAsync(Path.Combine(_root, "RepoA", "AppA", "Program.cs"), Ct), StringComparison.Ordinal);
        await AssertNoErrorsAsync(services);
    }

    [Fact]
    public async Task Server_OverStdio_LoadsTwoSolutionsAndAppendsAThird()
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "roslyn-mcp",
            Command = "dotnet",
            Arguments = [TestAssets.ServerAssemblyPath, "--solution", RepoA, "--searchRoots", _root],
            WorkingDirectory = _root,
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: Ct);

        var appended = await client.CallToolAsync("load_solution", new Dictionary<string, object?> { ["path"] = RepoB, ["append"] = true }, cancellationToken: Ct);
        var callers = await client.CallToolAsync("find_references", new Dictionary<string, object?> { ["symbolName"] = "Clock.Now" }, cancellationToken: Ct);

        var appendedText = string.Concat(appended.Content.OfType<TextContentBlock>().Select(c => c.Text));
        Assert.NotEqual(true, appended.IsError);
        Assert.Contains("RepoA.sln", appendedText, StringComparison.Ordinal);
        Assert.Contains("RepoB.slnx", appendedText, StringComparison.Ordinal);
        Assert.Contains("Program.cs", string.Concat(callers.Content.OfType<TextContentBlock>().Select(c => c.Text)), StringComparison.Ordinal);
    }
}
