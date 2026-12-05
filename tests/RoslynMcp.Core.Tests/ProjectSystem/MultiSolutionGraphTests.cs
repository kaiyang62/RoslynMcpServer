using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.ProjectSystem;

/// <summary>
/// Two repositories, each with its own solution. RepoA's app references RepoB's projects by ProjectReference
/// and through a DLL in a shared drop folder, and both repos restore packages.config packages next to their solution.
/// </summary>
public sealed class MultiSolutionGraphTests
{
    internal static InMemoryFileSystem TwoRepositories() => new InMemoryFileSystem()
        .Add("RepoA/RepoA.sln", """
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "AppA", "AppA\AppA.csproj", "{1}"
            EndProject
            """)
        .Add("RepoA/AppA/AppA.csproj", """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
              <ItemGroup>
                <Reference Include="SharedLib"><HintPath>..\..\Drops\SharedLib.dll</HintPath></Reference>
                <Reference Include="Vendor"><HintPath>$(SolutionDir)packages\Vendor.1.0.0\lib\net45\Vendor.dll</HintPath></Reference>
              </ItemGroup>
              <ItemGroup><ProjectReference Include="..\..\RepoB\Core\Core.csproj" /></ItemGroup>
              <ItemGroup><Compile Include="Program.cs" /></ItemGroup>
            </Project>
            """)
        .Add("RepoA/AppA/Program.cs", "namespace AppA { internal static class Program { private static int Main() { return new SharedLib.Formatter().Width + Core.Clock.Ticks; } } }")
        .Add("RepoB/RepoB.sln", """
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Core", "Core\Core.csproj", "{2}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Shared.Library", "Shared\Shared.Library.csproj", "{3}"
            EndProject
            """)
        .Add("RepoB/Core/Core.csproj", """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
              <ItemGroup>
                <Reference Include="Tool"><HintPath>$(SolutionDir)packages\Tool.2.0.0\lib\net45\Tool.dll</HintPath></Reference>
              </ItemGroup>
              <ItemGroup><Compile Include="Clock.cs" /></ItemGroup>
            </Project>
            """)
        .Add("RepoB/Core/Clock.cs", "namespace Core { public static class Clock { public const int Ticks = 1; } }")
        .Add("RepoB/Shared/Shared.Library.csproj", """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup>
                <AssemblyName>SharedLib</AssemblyName>
                <TargetFrameworkVersion>v4.8</TargetFrameworkVersion>
              </PropertyGroup>
              <ItemGroup><Compile Include="Formatter.cs" /></ItemGroup>
            </Project>
            """)
        .Add("RepoB/Shared/Formatter.cs", "namespace SharedLib { public class Formatter { public int Width { get { return 80; } } } }");

    private static ProjectGraph Load(InMemoryFileSystem fs, ProjectEvaluationOptions options, params string[] solutions) =>
        ProjectGraphLoader.Create(fs, options).Load(solutions.Select(InMemoryFileSystem.PathOf).ToArray());

    private static LoadedProject Project(ProjectGraph graph, string name) => graph.Projects.Single(p => p.Definition.Name == name);

    [Fact]
    public void Load_SeveralSolutions_LoadsEachProjectOnce_AndRecordsItsSolutions()
    {
        var graph = Load(TwoRepositories(), new ProjectEvaluationOptions(), "RepoA/RepoA.sln", "RepoB/RepoB.sln");

        Assert.Equal(["AppA", "Core", "Shared.Library"], graph.Projects.Select(p => p.Definition.Name).Order());
        Assert.Equal([InMemoryFileSystem.PathOf("RepoA/RepoA.sln")], Project(graph, "AppA").Solutions);
        Assert.Equal([InMemoryFileSystem.PathOf("RepoB/RepoB.sln")], Project(graph, "Core").Solutions);
        Assert.Equal(["Core", "Shared.Library"], Project(graph, "AppA").ProjectReferences.Select(Path.GetFileNameWithoutExtension).Order());
    }

    [Fact]
    public void Load_OneSolution_WithSearchRoots_FindsTheProjectBehindADllInASharedDropFolder()
    {
        var options = new ProjectEvaluationOptions { ProjectSearchRoots = [InMemoryFileSystem.Root] };

        var graph = Load(TwoRepositories(), options, "RepoA/RepoA.sln");

        var shared = Project(graph, "Shared.Library");
        Assert.False(shared.IsInSolution);
        Assert.Contains(shared.Definition.FilePath, Project(graph, "AppA").ProjectReferences);
        Assert.DoesNotContain(Project(graph, "AppA").AssemblyReferences, r => r.Name == "SharedLib");
    }

    [Fact]
    public void Load_OneSolution_WithoutSearchRoots_KeepsTheDropFolderDllAsAnAssemblyReference()
    {
        var graph = Load(TwoRepositories(), new ProjectEvaluationOptions(), "RepoA/RepoA.sln");

        Assert.DoesNotContain(graph.Projects, p => p.Definition.Name == "Shared.Library");
        Assert.Contains(Project(graph, "AppA").AssemblyReferences, r => r.Name == "SharedLib");
    }

    [Fact]
    public void Load_EachProjectResolvesSolutionDirAgainstItsOwnSolution()
    {
        var graph = Load(TwoRepositories(), new ProjectEvaluationOptions(), "RepoA/RepoA.sln");

        Assert.Equal(
            InMemoryFileSystem.PathOf("RepoA/packages/Vendor.1.0.0/lib/net45/Vendor.dll"),
            Project(graph, "AppA").AssemblyReferences.Single(r => r.Name == "Vendor").HintPath);
        Assert.Equal(
            InMemoryFileSystem.PathOf("RepoB/packages/Tool.2.0.0/lib/net45/Tool.dll"),
            Project(graph, "Core").AssemblyReferences.Single(r => r.Name == "Tool").HintPath);
    }

    [Fact]
    public void Load_AmbiguousAssemblyNameInSearchRoots_PicksOneAndWarns()
    {
        var fs = TwoRepositories().Add("RepoC/Other/SharedLib.csproj", """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
            </Project>
            """);

        var graph = Load(fs, new ProjectEvaluationOptions { ProjectSearchRoots = [InMemoryFileSystem.Root] }, "RepoA/RepoA.sln");

        Assert.Single(graph.Projects, p => p.Definition.AssemblyName == "SharedLib");
        Assert.Contains(graph.Warnings, w => w.Contains("SharedLib", StringComparison.Ordinal) && w.Contains("several projects", StringComparison.Ordinal));
    }

    [Fact]
    public void Load_SameAssemblyNameInTwoLoadedSolutions_PrefersTheProjectNearestTheHintPath()
    {
        var fs = TwoRepositories()
            .Add("RepoA/Drops/SharedLib/SharedLib.csproj", """
                <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
                </Project>
                """)
            .Add("RepoA/AppA/AppA.csproj", """
                <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
                  <ItemGroup><Reference Include="SharedLib"><HintPath>..\Drops\SharedLib\bin\Debug\SharedLib.dll</HintPath></Reference></ItemGroup>
                </Project>
                """);

        var graph = Load(fs, new ProjectEvaluationOptions(), "RepoA/RepoA.sln", "RepoB/RepoB.sln");

        Assert.Equal([InMemoryFileSystem.PathOf("RepoA/Drops/SharedLib/SharedLib.csproj")], Project(graph, "AppA").ProjectReferences);
    }
}
