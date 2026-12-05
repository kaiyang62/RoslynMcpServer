using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.ProjectSystem;

public sealed class ProjectFileReaderTests
{
    private static ProjectDefinition Read(InMemoryFileSystem fs, string relativePath) =>
        new ProjectFileReader(fs, new ProjectEvaluationOptions()).Read(InMemoryFileSystem.PathOf(relativePath));

    [Fact]
    public void Read_SdkProject_AppliesSdkDefaults()
    {
        var fs = new InMemoryFileSystem().Add("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="..\Lib\Lib.csproj" />
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
                <Using Include="System.Text" />
              </ItemGroup>
            </Project>
            """);

        var project = Read(fs, "src/App/App.csproj");

        Assert.Equal(ProjectStyle.Sdk, project.Style);
        Assert.Equal("App", project.AssemblyName);
        Assert.Equal("net8.0", project.TargetFramework.Moniker);
        Assert.True(project.NullableEnabled);
        Assert.True(project.ImplicitUsings);
        Assert.True(project.EnableDefaultCompileItems);
        Assert.Equal("Exe", project.OutputType);
        Assert.Equal([InMemoryFileSystem.PathOf("src/Lib/Lib.csproj")], project.ProjectReferences);
        Assert.Equal(new PackageReference("Newtonsoft.Json", "13.0.3"), Assert.Single(project.PackageReferences));
        Assert.Contains(project.Usings, u => u.Namespace == "System.Text");
        Assert.Contains("DEBUG", project.DefineConstants);
        Assert.Contains("NET8_0", project.DefineConstants);
    }

    [Fact]
    public void Read_SdkProject_WithMultipleTargets_UsesFirstAsPrimary()
    {
        var fs = new InMemoryFileSystem().Add("A/A.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net48;net8.0</TargetFrameworks></PropertyGroup>
            </Project>
            """);

        var project = Read(fs, "A/A.csproj");

        Assert.Equal(["net48", "net8.0"], project.TargetFrameworks.Select(t => t.Moniker));
        Assert.Equal("net48", project.TargetFramework.Moniker);
    }

    [Fact]
    public void Read_LegacyProject_EvaluatesConfigurationConditionsAndHintPaths()
    {
        var fs = new InMemoryFileSystem().Add("legacy/App/App.csproj", """
            <?xml version="1.0" encoding="utf-8"?>
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <Import Project="$(MSBuildExtensionsPath)\$(MSBuildToolsVersion)\Microsoft.Common.props" Condition="Exists('$(MSBuildExtensionsPath)\$(MSBuildToolsVersion)\Microsoft.Common.props')" />
              <PropertyGroup>
                <Configuration Condition=" '$(Configuration)' == '' ">Debug</Configuration>
                <Platform Condition=" '$(Platform)' == '' ">AnyCPU</Platform>
                <OutputType>WinExe</OutputType>
                <AssemblyName>Contoso.App</AssemblyName>
                <TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion>
              </PropertyGroup>
              <PropertyGroup Condition=" '$(Configuration)|$(Platform)' == 'Debug|AnyCPU' ">
                <DefineConstants>DEBUG;TRACE;LEGACY_FEATURE</DefineConstants>
              </PropertyGroup>
              <PropertyGroup Condition=" '$(Configuration)|$(Platform)' == 'Release|AnyCPU' ">
                <DefineConstants>TRACE;RELEASE_ONLY</DefineConstants>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="System" />
                <Reference Include="Contoso.Lib, Version=1.0.0.0, Culture=neutral, processorArchitecture=MSIL">
                  <HintPath>..\Lib\bin\$(Configuration)\Contoso.Lib.dll</HintPath>
                </Reference>
              </ItemGroup>
              <ItemGroup>
                <Compile Include="Program.cs" />
                <Compile Include="Properties\AssemblyInfo.cs" />
              </ItemGroup>
              <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
            </Project>
            """);

        var project = Read(fs, "legacy/App/App.csproj");

        Assert.Equal(ProjectStyle.Legacy, project.Style);
        Assert.Equal("Contoso.App", project.AssemblyName);
        Assert.Equal("net472", project.TargetFramework.Moniker);
        Assert.Equal("WinExe", project.OutputType);
        Assert.False(project.EnableDefaultCompileItems);
        Assert.Contains("LEGACY_FEATURE", project.DefineConstants);
        Assert.DoesNotContain("RELEASE_ONLY", project.DefineConstants);
        Assert.Contains("NETFRAMEWORK", project.DefineConstants);

        var lib = Assert.Single(project.AssemblyReferences, r => r.Name == "Contoso.Lib");
        Assert.Equal(InMemoryFileSystem.PathOf("legacy/Lib/bin/Debug/Contoso.Lib.dll"), lib.HintPath);
        Assert.Null(Assert.Single(project.AssemblyReferences, r => r.Name == "System").HintPath);
        Assert.Equal(["Program.cs", "Properties/AssemblyInfo.cs"], project.CompileItems.Select(i => i.Pattern));
    }

    [Fact]
    public void Read_ImportsNearestDirectoryBuildPropsAndCentralPackageVersions()
    {
        var fs = new InMemoryFileSystem()
            .Add("Directory.Build.props", """
                <Project>
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <LangVersion>12</LangVersion>
                    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                  </PropertyGroup>
                </Project>
                """)
            .Add("Directory.Packages.props", """
                <Project>
                  <ItemGroup><PackageVersion Include="Serilog" Version="4.0.0" /></ItemGroup>
                </Project>
                """)
            .Add("src/A/A.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup><PackageReference Include="Serilog" /></ItemGroup>
                </Project>
                """);

        var project = Read(fs, "src/A/A.csproj");

        Assert.Equal("net9.0", project.TargetFramework.Moniker);
        Assert.Equal("12", project.LangVersion);
        Assert.True(project.AllowUnsafeBlocks);
        Assert.Equal(new PackageReference("Serilog", "4.0.0"), Assert.Single(project.PackageReferences));
    }

    [Fact]
    public void Read_SdkProject_RecordsCompileRemoveAndDisabledDefaults()
    {
        var fs = new InMemoryFileSystem().Add("A/A.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="**\*.cs" Exclude="Generated\**" />
                <Compile Remove="Old\*.cs" />
                <Compile Include="..\Shared\Shared.cs" Link="Shared.cs" />
              </ItemGroup>
            </Project>
            """);

        var project = Read(fs, "A/A.csproj");

        Assert.False(project.EnableDefaultCompileItems);
        Assert.Collection(
            project.CompileItems,
            i => Assert.Equal((CompileItemKind.Include, "**/*.cs", "Generated/**"), (i.Kind, i.Pattern, i.Exclude)),
            i => Assert.Equal((CompileItemKind.Remove, "Old/*.cs"), (i.Kind, i.Pattern)),
            i => Assert.Equal((CompileItemKind.Include, "../Shared/Shared.cs"), (i.Kind, i.Pattern)));
    }

    [Fact]
    public void Read_ForOneTargetFramework_EvaluatesConditionsLikeAnInnerBuild()
    {
        var fs = new InMemoryFileSystem().Add("A/A.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net48;net8.0</TargetFrameworks></PropertyGroup>
              <PropertyGroup Condition="'$(TargetFramework)' == 'net48'">
                <DefineConstants>$(DefineConstants);LEGACY_TARGET</DefineConstants>
              </PropertyGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net48'">
                <PackageReference Include="System.ValueTuple" Version="4.5.0" />
              </ItemGroup>
            </Project>
            """);
        var reader = new ProjectFileReader(fs, new ProjectEvaluationOptions());

        var net48 = reader.Read(InMemoryFileSystem.PathOf("A/A.csproj"), "net48");
        var net8 = reader.Read(InMemoryFileSystem.PathOf("A/A.csproj"), "net8.0");

        Assert.Equal(["net48"], net48.TargetFrameworks.Select(t => t.Moniker));
        Assert.Contains("LEGACY_TARGET", net48.DefineConstants);
        Assert.Contains("NET48", net48.DefineConstants);
        Assert.Single(net48.PackageReferences);
        Assert.Equal(["net8.0"], net8.TargetFrameworks.Select(t => t.Moniker));
        Assert.DoesNotContain("LEGACY_TARGET", net8.DefineConstants);
        Assert.Empty(net8.PackageReferences);
    }

    private const string PackagesConfigProject = """
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
          <ItemGroup>
            <Reference Include="Vendor"><HintPath>$(SolutionDir)packages\Vendor.1.0.0\lib\net45\Vendor.dll</HintPath></Reference>
          </ItemGroup>
        </Project>
        """;

    [Fact]
    public void Read_SolutionDirInHintPath_UsesTheGivenSolutionDirectory()
    {
        var fs = new InMemoryFileSystem().Add("RepoA/src/App/App.csproj", PackagesConfigProject);

        var project = new ProjectFileReader(fs, new ProjectEvaluationOptions())
            .Read(InMemoryFileSystem.PathOf("RepoA/src/App/App.csproj"), targetFramework: null, solutionDirectory: InMemoryFileSystem.PathOf("RepoA"));

        Assert.Equal(InMemoryFileSystem.PathOf("RepoA/packages/Vendor.1.0.0/lib/net45/Vendor.dll"), project.AssemblyReferences.Single().HintPath);
        Assert.Equal("RepoA" + Path.DirectorySeparatorChar, project.GetProperty("SolutionDir")![^6..]);
    }

    [Fact]
    public void Read_SolutionDirInHintPath_DefaultsToNearestFolderWithASolution()
    {
        var fs = new InMemoryFileSystem()
            .Add("RepoA/RepoA.sln")
            .Add("RepoA/src/App/App.csproj", PackagesConfigProject);

        var project = new ProjectFileReader(fs, new ProjectEvaluationOptions()).Read(InMemoryFileSystem.PathOf("RepoA/src/App/App.csproj"));

        Assert.Equal(InMemoryFileSystem.PathOf("RepoA/packages/Vendor.1.0.0/lib/net45/Vendor.dll"), project.AssemblyReferences.Single().HintPath);
    }

    [Fact]
    public void Read_LegacyProject_IgnoresInheritedTargetFrameworkProperty()
    {
        var fs = new InMemoryFileSystem()
            .Add("Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>")
            .Add("L/L.csproj", """
                <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <PropertyGroup><TargetFrameworkVersion>v4.6.1</TargetFrameworkVersion></PropertyGroup>
                </Project>
                """);

        Assert.Equal("net461", Read(fs, "L/L.csproj").TargetFramework.Moniker);
    }

    [Fact]
    public void Read_WebSdkProject_AddsAspNetCoreFrameworkReference()
    {
        var fs = new InMemoryFileSystem().Add("Web/Web.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
            </Project>
            """);

        var project = Read(fs, "Web/Web.csproj");

        Assert.Contains("Microsoft.AspNetCore.App", project.FrameworkReferences);
    }
}
