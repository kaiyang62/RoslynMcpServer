using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Fakes;

/// <summary>Composes a <see cref="WorkspaceManager"/> over an in-memory file system.</summary>
internal static class TestWorkspaces
{
    public const string SdkProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    public static WorkspaceManager CreateManager(InMemoryFileSystem fileSystem, WorkspaceManagerOptions? options = null)
    {
        var evaluation = new ProjectEvaluationOptions();
        var sources = new SourceFileResolver(fileSystem);
        var references = new MetadataReferenceResolver(
            fileSystem,
            new FrameworkReferenceResolver([new RuntimeFallbackFrameworkProvider()]),
            new PackageReferenceResolver(fileSystem, InMemoryFileSystem.PathOf("nuget")));
        var builder = new WorkspaceBuilder(fileSystem, sources, references, new CachingMetadataReferenceProvider(), new IsolatedAnalyzerReferenceProvider());
        return new WorkspaceManager(ProjectGraphLoader.Create(fileSystem, evaluation), builder, sources, fileSystem, options ?? new WorkspaceManagerOptions());
    }

    /// <summary>A single SDK project at /repo/App/App.csproj with the given files (paths relative to App/).</summary>
    public static async Task<WorkspaceManager> LoadSdkProjectAsync(params (string Path, string Content)[] files)
    {
        var fs = new InMemoryFileSystem().Add("App/App.csproj", SdkProject);
        foreach (var (path, content) in files)
        {
            fs.Add("App/" + path, content);
        }

        var manager = CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), TestContext.Current.CancellationToken);
        return manager;
    }
}
