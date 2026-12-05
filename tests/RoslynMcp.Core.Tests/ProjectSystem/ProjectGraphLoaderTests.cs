using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.ProjectSystem;

public sealed class ProjectGraphLoaderTests
{
    private const string LegacyLib = """
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup>
            <AssemblyName>Contoso.Lib</AssemblyName>
            <TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion>
          </PropertyGroup>
          <ItemGroup><Compile Include="Calc.cs" /></ItemGroup>
        </Project>
        """;

    private const string LegacyApp = """
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
          <ItemGroup>
            <Reference Include="System" />
            <Reference Include="Contoso.Lib">
              <HintPath>..\Lib\bin\Debug\Contoso.Lib.dll</HintPath>
            </Reference>
            <Reference Include="Contoso.Utils">
              <HintPath>..\Utils\bin\Release\Contoso.Utils.dll</HintPath>
            </Reference>
            <Reference Include="ThirdParty">
              <HintPath>..\..\packages\ThirdParty.1.0.0\lib\net45\ThirdParty.dll</HintPath>
            </Reference>
          </ItemGroup>
          <ItemGroup><Compile Include="Program.cs" /></ItemGroup>
        </Project>
        """;

    private const string LegacyUtils = """
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup>
            <AssemblyName>Contoso.Utils</AssemblyName>
            <TargetFrameworkVersion>v4.8</TargetFrameworkVersion>
          </PropertyGroup>
        </Project>
        """;

    private static InMemoryFileSystem CreateLegacySolution() => new InMemoryFileSystem()
        .Add("All.sln", """
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Lib", "legacy\Lib\Lib.csproj", "{1}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "legacy\App\App.csproj", "{2}"
            EndProject
            """)
        .Add("legacy/Lib/Lib.csproj", LegacyLib)
        .Add("legacy/App/App.csproj", LegacyApp)
        .Add("legacy/Utils/Contoso.Utils.csproj", LegacyUtils)
        .Add("packages/ThirdParty.1.0.0/lib/net45/ThirdParty.dll");

    private static ProjectGraph Load(InMemoryFileSystem fs, string path) =>
        ProjectGraphLoader.Create(fs, new ProjectEvaluationOptions()).Load(InMemoryFileSystem.PathOf(path));

    [Fact]
    public void Load_MapsHintPathDllOfSolutionProjectToProjectReference()
    {
        var graph = Load(CreateLegacySolution(), "All.sln");

        var app = graph.Projects.Single(p => p.Definition.Name == "App");
        Assert.Contains(InMemoryFileSystem.PathOf("legacy/Lib/Lib.csproj"), app.ProjectReferences);
        Assert.DoesNotContain(app.AssemblyReferences, r => r.Name == "Contoso.Lib");
    }

    [Fact]
    public void Load_DiscoversProjectOutsideSolutionThatProducesHintPathDll()
    {
        var graph = Load(CreateLegacySolution(), "All.sln");

        var utils = graph.Projects.Single(p => p.Definition.AssemblyName == "Contoso.Utils");
        Assert.False(utils.IsInSolution);
        var app = graph.Projects.Single(p => p.Definition.Name == "App");
        Assert.Contains(utils.Definition.FilePath, app.ProjectReferences);
    }

    [Fact]
    public void Load_KeepsThirdPartyHintPathAsAssemblyReference()
    {
        var graph = Load(CreateLegacySolution(), "All.sln");

        var app = graph.Projects.Single(p => p.Definition.Name == "App");
        var thirdParty = Assert.Single(app.AssemblyReferences, r => r.Name == "ThirdParty");
        Assert.Equal(InMemoryFileSystem.PathOf("packages/ThirdParty.1.0.0/lib/net45/ThirdParty.dll"), thirdParty.HintPath);
    }

    [Fact]
    public void Load_OrdersProjectsSoDependenciesComeFirst_AndFollowsProjectReferencesOutsideSolution()
    {
        var fs = new InMemoryFileSystem()
            .Add("One.slnx", """<Solution><Project Path="src/App/App.csproj" /></Solution>""")
            .Add("src/App/App.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Lib\Lib.csproj" /></ItemGroup>
                </Project>
                """)
            .Add("src/Lib/Lib.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");

        var graph = Load(fs, "One.slnx");

        Assert.Equal(["Lib", "App"], graph.Projects.Select(p => p.Definition.Name));
    }

    [Fact]
    public void Load_MultiTargetedProject_HasOneInnerBuildPerFramework_WithItsOwnReferences()
    {
        var fs = new InMemoryFileSystem()
            .Add("A/A.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks></PropertyGroup>
                  <ItemGroup Condition="'$(TargetFramework)' == 'net8.0'">
                    <ProjectReference Include="..\Modern\Modern.csproj" />
                  </ItemGroup>
                </Project>
                """)
            .Add("Modern/Modern.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");

        var graph = Load(fs, "A/A.csproj");

        var a = graph.Projects.Single(p => p.Definition.Name == "A");
        Assert.Equal(["netstandard2.0", "net8.0"], a.InnerBuilds.Select(b => b.Definition.TargetFramework.Moniker));
        Assert.Empty(a.InnerBuilds[0].ProjectReferences);
        Assert.Equal([InMemoryFileSystem.PathOf("Modern/Modern.csproj")], a.InnerBuilds[1].ProjectReferences);
        Assert.Equal(["Modern", "A"], graph.Projects.Select(p => p.Definition.Name));
    }

    [Fact]
    public void Load_WithAllTargetFrameworksDisabled_HasNoInnerBuilds()
    {
        var fs = new InMemoryFileSystem().Add("A/A.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks></PropertyGroup></Project>""");

        var graph = ProjectGraphLoader.Create(fs, new ProjectEvaluationOptions { AnalyzeAllTargetFrameworks = false }).Load(InMemoryFileSystem.PathOf("A/A.csproj"));

        Assert.Empty(Assert.Single(graph.Projects).InnerBuilds);
    }

    [Fact]
    public void Load_ReportsMissingProjectsAsWarnings()
    {
        var fs = new InMemoryFileSystem()
            .Add("One.slnx", """<Solution><Project Path="src/Gone/Gone.csproj" /><Project Path="src/A/A.csproj" /></Solution>""")
            .Add("src/A/A.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");

        var graph = Load(fs, "One.slnx");

        Assert.Single(graph.Projects);
        Assert.Contains(graph.Warnings, w => w.Contains("Gone.csproj", StringComparison.Ordinal));
    }

    [Fact]
    public void Load_ToleratesProjectReferenceCycles()
    {
        var fs = new InMemoryFileSystem()
            .Add("A/A.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="..\B\B.csproj" /></ItemGroup></Project>""")
            .Add("B/B.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="..\A\A.csproj" /></ItemGroup></Project>""");

        var graph = Load(fs, "A/A.csproj");

        Assert.Equal(2, graph.Projects.Count);
        Assert.Contains(graph.Warnings, w => w.Contains("cycle", StringComparison.OrdinalIgnoreCase));
    }
}
