using Microsoft.CodeAnalysis;
using RoslynMcp.Core.Tests.Fakes;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Workspace;

public sealed class WorkspaceManagerTests
{
    private const string LegacyLibProject = """
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup>
            <Configuration Condition=" '$(Configuration)' == '' ">Debug</Configuration>
            <AssemblyName>Contoso.Lib</AssemblyName>
            <TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion>
          </PropertyGroup>
          <PropertyGroup Condition=" '$(Configuration)' == 'Debug' ">
            <DefineConstants>DEBUG;LEGACY_FEATURE</DefineConstants>
          </PropertyGroup>
          <ItemGroup><Compile Include="Calculator.cs" /></ItemGroup>
        </Project>
        """;

    private const string LegacyAppProject = """
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion><OutputType>Exe</OutputType></PropertyGroup>
          <ItemGroup>
            <Reference Include="System" />
            <Reference Include="Contoso.Lib"><HintPath>..\Lib\bin\Debug\Contoso.Lib.dll</HintPath></Reference>
          </ItemGroup>
          <ItemGroup><Compile Include="Program.cs" /></ItemGroup>
        </Project>
        """;

    private static InMemoryFileSystem LegacySolution() => new InMemoryFileSystem()
        .Add("Legacy.sln", """
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Lib", "Lib\Lib.csproj", "{1}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "App\App.csproj", "{2}"
            EndProject
            """)
        .Add("Lib/Lib.csproj", LegacyLibProject)
        .Add("Lib/Calculator.cs", """
            namespace Contoso
            {
                public class Calculator
                {
            #if LEGACY_FEATURE
                    public int Add(int a, int b) { return a + b; }
            #endif
                }
            }
            """)
        .Add("App/App.csproj", LegacyAppProject)
        .Add("App/Program.cs", """
            namespace Contoso.App
            {
                internal static class Program
                {
                    private static void Main() { var sum = new Contoso.Calculator().Add(1, 2); }
                }
            }
            """);

    private static async Task<Diagnostic[]> ErrorsAsync(Project project) =>
        (await project.GetCompilationAsync(TestContext.Current.CancellationToken))!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();

    [Fact]
    public async Task Load_SdkProject_CompilesWithImplicitUsings()
    {
        var manager = await TestWorkspaces.LoadSdkProjectAsync(("Numbers.cs", """
            namespace App;
            public static class Numbers
            {
                public static List<int> Evens(IEnumerable<int> source) => source.Where(n => n % 2 == 0).ToList();
            }
            """));

        var solution = await manager.GetSolutionAsync(TestContext.Current.CancellationToken);

        var project = Assert.Single(solution.Projects);
        Assert.Empty(await ErrorsAsync(project));
    }

    [Fact]
    public async Task Load_LegacySolution_UsesDefineConstantsAndMapsHintPathDllToProject()
    {
        var manager = TestWorkspaces.CreateManager(LegacySolution());

        var summary = await manager.LoadAsync(InMemoryFileSystem.PathOf("Legacy.sln"), TestContext.Current.CancellationToken);
        var solution = await manager.GetSolutionAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, summary.Projects.Count);
        var app = solution.Projects.Single(p => p.Name == "App");
        Assert.Single(app.ProjectReferences);
        Assert.Empty(await ErrorsAsync(app));
        Assert.Contains(summary.Projects, p => p.Name == "App" && p.ProjectReferences.Contains("Lib"));
    }

    [Fact]
    public async Task GetSolution_PicksUpEditedAddedAndDeletedFiles()
    {
        var fs = new InMemoryFileSystem()
            .Add("App/App.csproj", TestWorkspaces.SdkProject)
            .Add("App/A.cs", "class A { }")
            .Add("App/B.cs", "class B { }");
        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), TestContext.Current.CancellationToken);

        fs.Add("App/A.cs", "class A { void Changed() { } }");
        fs.Add("App/C.cs", "class C { }");
        fs.Delete("App/B.cs");
        var solution = await manager.GetSolutionAsync(TestContext.Current.CancellationToken);

        var documents = solution.Projects.Single().Documents.Where(d => d.FilePath!.EndsWith(".cs", StringComparison.Ordinal) && !d.FilePath.Contains("obj", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["A.cs", "C.cs"], documents.Select(d => d.Name).Order());
        var text = await documents.Single(d => d.Name == "A.cs").GetTextAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Changed", text.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetSolution_ReloadsWhenProjectFileChanges()
    {
        var fs = LegacySolution().Add("Lib/Extra.cs", "namespace Contoso { public class Extra { } }");
        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("Legacy.sln"), TestContext.Current.CancellationToken);

        fs.Add("Lib/Lib.csproj", LegacyLibProject.Replace("<Compile Include=\"Calculator.cs\" />", "<Compile Include=\"Calculator.cs\" /><Compile Include=\"Extra.cs\" />", StringComparison.Ordinal));
        var solution = await manager.GetSolutionAsync(TestContext.Current.CancellationToken);

        Assert.Contains(solution.Projects.Single(p => p.Name == "Lib").Documents, d => d.Name == "Extra.cs");
    }

    [Fact]
    public async Task GetSolution_WithoutLoad_AutoLoadsSingleSolutionInWorkingDirectory()
    {
        var manager = TestWorkspaces.CreateManager(LegacySolution(), new WorkspaceManagerOptions { WorkingDirectory = InMemoryFileSystem.Root });

        var solution = await manager.GetSolutionAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, solution.Projects.Count());
    }

    [Fact]
    public async Task GetSolution_WithoutLoadAndNothingToDiscover_Throws()
    {
        var manager = TestWorkspaces.CreateManager(new InMemoryFileSystem(), new WorkspaceManagerOptions { WorkingDirectory = InMemoryFileSystem.Root });

        await Assert.ThrowsAsync<WorkspaceNotLoadedException>(() => manager.GetSolutionAsync(TestContext.Current.CancellationToken));
    }
}
