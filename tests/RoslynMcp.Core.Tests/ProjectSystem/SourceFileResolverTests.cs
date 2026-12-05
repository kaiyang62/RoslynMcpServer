using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.ProjectSystem;

public sealed class SourceFileResolverTests
{
    private static IReadOnlyList<string> Resolve(InMemoryFileSystem fs, string projectPath)
    {
        var project = new ProjectFileReader(fs, new ProjectEvaluationOptions()).Read(InMemoryFileSystem.PathOf(projectPath));
        return new SourceFileResolver(fs).Resolve(project);
    }

    [Fact]
    public void Resolve_SdkProject_GlobsSourcesAndSkipsBinObjAndHiddenFolders()
    {
        var fs = new InMemoryFileSystem()
            .Add("A/A.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""")
            .Add("A/Program.cs")
            .Add("A/Services/Service.cs")
            .Add("A/Old/Legacy.cs")
            .Add("A/bin/Debug/Gen.cs")
            .Add("A/obj/Debug/A.AssemblyInfo.cs")
            .Add("A/.vs/x.cs")
            .Add("A/readme.md");

        var files = Resolve(fs, "A/A.csproj");

        Assert.Equal(
            new[] { "A/Old/Legacy.cs", "A/Program.cs", "A/Services/Service.cs" }.Select(InMemoryFileSystem.PathOf),
            files);
    }

    [Fact]
    public void Resolve_SdkProject_HonoursRemoveAndLinkedIncludes()
    {
        var fs = new InMemoryFileSystem()
            .Add("A/A.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <Compile Remove="Old\**" />
                    <Compile Include="..\Shared\Shared.cs" />
                  </ItemGroup>
                </Project>
                """)
            .Add("A/Program.cs")
            .Add("A/Old/Legacy.cs")
            .Add("Shared/Shared.cs");

        var files = Resolve(fs, "A/A.csproj");

        Assert.Equal(new[] { "A/Program.cs", "Shared/Shared.cs" }.Select(InMemoryFileSystem.PathOf), files);
    }

    [Fact]
    public void Resolve_LegacyProject_UsesOnlyExplicitCompileItemsThatExist()
    {
        var fs = new InMemoryFileSystem()
            .Add("L/L.csproj", """
                <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
                  <ItemGroup>
                    <Compile Include="Program.cs" />
                    <Compile Include="Properties\AssemblyInfo.cs" />
                    <Compile Include="Missing.cs" />
                  </ItemGroup>
                </Project>
                """)
            .Add("L/Program.cs")
            .Add("L/Properties/AssemblyInfo.cs")
            .Add("L/NotInProject.cs");

        var files = Resolve(fs, "L/L.csproj");

        Assert.Equal(new[] { "L/Program.cs", "L/Properties/AssemblyInfo.cs" }.Select(InMemoryFileSystem.PathOf), files);
    }
}
