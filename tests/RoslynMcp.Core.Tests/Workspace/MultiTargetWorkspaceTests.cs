using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.Workspace;

public sealed class MultiTargetWorkspaceTests
{
    private const string SharedProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks>
            <LangVersion>latest</LangVersion>
          </PropertyGroup>
        </Project>
        """;

    private const string SharedCode = """
        namespace Shared
        {
            public static class Api
            {
                public static int Everywhere() => 1;
        #if NET8_0_OR_GREATER
                public static int ModernOnly() => 2;
        #else
                public static int LegacyOnly() => MissingOnLegacy();
        #endif
            }
        }
        """;

    private const string LegacyConsumer = """
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup><TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion></PropertyGroup>
          <ItemGroup><ProjectReference Include="..\Shared\Shared.csproj" /></ItemGroup>
          <ItemGroup><Compile Include="Use.cs" /></ItemGroup>
        </Project>
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(InMemoryFileSystem Fs, Microsoft.CodeAnalysis.Solution Solution, RoslynMcp.Core.Workspace.WorkspaceManager Manager)> LoadAsync()
    {
        var fs = new InMemoryFileSystem()
            .Add("All.slnx", """<Solution><Project Path="Shared/Shared.csproj" /><Project Path="Modern/Modern.csproj" /><Project Path="Legacy/Legacy.csproj" /></Solution>""")
            .Add("Shared/Shared.csproj", SharedProject)
            .Add("Shared/Api.cs", SharedCode)
            .Add("Modern/Modern.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Shared\Shared.csproj" /></ItemGroup>
                </Project>
                """)
            .Add("Modern/Use.cs", "namespace Modern { public static class Use { public static int M() => Shared.Api.ModernOnly() + Shared.Api.Everywhere(); } }")
            .Add("Legacy/Legacy.csproj", LegacyConsumer)
            .Add("Legacy/Use.cs", "namespace Legacy { public static class Use { public static int M() { return Shared.Api.Everywhere(); } } }");
        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("All.slnx"), Ct);
        return (fs, await manager.GetSolutionAsync(Ct), manager);
    }

    [Fact]
    public async Task EachTargetFramework_BecomesItsOwnProject()
    {
        var (_, solution, manager) = await LoadAsync();

        Assert.Equal(["Legacy", "Modern", "Shared(net8.0)", "Shared(netstandard2.0)"], solution.Projects.Select(p => p.Name).Order());
        var shared = manager.Summary!.Projects.Where(p => p.FilePath.EndsWith("Shared.csproj", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["net8.0", "netstandard2.0"], shared.Select(p => p.TargetFramework).Order());
        Assert.All(shared, p => Assert.Equal(["netstandard2.0", "net8.0"], p.TargetFrameworks));
    }

    [Fact]
    public async Task Consumers_ReferenceTheBestMatchingFramework()
    {
        var (_, solution, manager) = await LoadAsync();

        Assert.Equal(["Shared(net8.0)"], manager.Summary!.Projects.Single(p => p.Name == "Modern").ProjectReferences);
        Assert.Equal(["Shared(netstandard2.0)"], manager.Summary.Projects.Single(p => p.Name == "Legacy").ProjectReferences);
        Assert.NotNull(solution);
    }

    [Fact]
    public async Task ValidateChanges_ChecksBothFrameworksAndTheirConsumers()
    {
        var (_, _, manager) = await LoadAsync();
        var service = new ChangeValidationService(manager, new AnalyzerService(new RoslynMcp.Core.Editing.CodeActionCatalog()));
        var change = new ProposedChange(InMemoryFileSystem.PathOf("Shared/Api.cs"), SharedCode.Replace("Everywhere", "Renamed", StringComparison.Ordinal));
        var result = await service.ValidateAsync([change], true, false, 100, 0, false, Ct);
        Assert.Equal(["Legacy", "Modern", "Shared(net8.0)", "Shared(netstandard2.0)"], result.AffectedProjects);
        Assert.Equal(2, result.Introduced.ErrorCount);
        Assert.Equal(0, result.Resolved.ErrorCount);
    }

    [Fact]
    public async Task Search_FindsSymbolsFromEveryFramework()
    {
        var (_, _, manager) = await LoadAsync();
        var search = new SymbolSearchService(manager);

        Assert.Single(await search.SearchAsync("ModernOnly", null, 10, Ct));
        Assert.Single(await search.SearchAsync("LegacyOnly", null, 10, Ct));
        Assert.Single(await search.SearchAsync("Everywhere", null, 10, Ct));
    }

    [Fact]
    public async Task FindReferences_CoversConsumersOfEveryFramework_WithoutDuplicates()
    {
        var (_, _, manager) = await LoadAsync();
        var references = new ReferenceService(manager, new SymbolResolver());

        var result = Assert.Single(await references.FindReferencesAsync(new SymbolQuery("Api.Everywhere"), 100, Ct));

        Assert.Equal(new[] { "Legacy/Use.cs", "Modern/Use.cs" }.Select(InMemoryFileSystem.PathOf), result.References.Select(r => r.FilePath).Order());
    }

    [Fact]
    public async Task Resolve_ByPosition_InsideFrameworkSpecificRegion()
    {
        var (_, solution, _) = await LoadAsync();

        var symbols = await new SymbolResolver().ResolveAsync(solution, new SymbolQuery("ModernOnly", InMemoryFileSystem.PathOf("Shared/Api.cs"), Line: 7), Ct);

        Assert.Equal("Shared.Api.ModernOnly()", Assert.Single(symbols).ToDisplayString());
    }

    [Fact]
    public async Task FileDiagnostics_NameTheFrameworksTheyOccurIn()
    {
        var (fs, _, manager) = await LoadAsync();
        var documents = new DocumentService(manager, fs);

        var report = await documents.GetDiagnosticsAsync(new DiagnosticsRequest(FilePath: InMemoryFileSystem.PathOf("Shared/Api.cs")), Ct);
        var project = await documents.GetDiagnosticsAsync(new DiagnosticsRequest(ProjectName: "Shared"), Ct);

        var error = Assert.Single(report.Diagnostics);
        Assert.Equal(("CS0103", 9), (error.Id, error.Location!.Line));
        Assert.Equal(["Shared(netstandard2.0)"], error.Projects);
        Assert.Equal("CS0103", Assert.Single(project.Diagnostics).Id);
    }
}
