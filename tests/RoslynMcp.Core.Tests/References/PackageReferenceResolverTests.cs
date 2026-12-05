using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.References;

public sealed class PackageReferenceResolverTests
{
    private static ProjectDefinition Project(string moniker, params PackageReference[] packages) => new()
    {
        FilePath = InMemoryFileSystem.PathOf("p/P.csproj"),
        Style = ProjectStyle.Sdk,
        AssemblyName = "P",
        TargetFrameworks = [TargetFramework.Parse(moniker)],
        PackageReferences = packages,
        Properties = new Dictionary<string, string> { ["BaseIntermediateOutputPath"] = "obj/" },
    };

    [Fact]
    public void Resolve_WithAssetsFile_ReturnsCompileAssetsIncludingTransitivePackages()
    {
        var nuget = InMemoryFileSystem.PathOf("nuget").Replace("\\", "\\\\", StringComparison.Ordinal);
        var fs = new InMemoryFileSystem()
            .Add("nuget/serilog/4.0.0/lib/net8.0/Serilog.dll")
            .Add("p/obj/project.assets.json", $$"""
                {
                  "version": 3,
                  "targets": {
                    "net8.0": {
                      "Serilog/4.0.0": { "type": "package", "compile": { "lib/net8.0/Serilog.dll": {} } },
                      "Tiny/1.0.0": { "type": "package", "compile": { "lib/netstandard2.0/_._": {} } },
                      "Other/1.0.0": { "type": "project", "compile": { "bin/placeholder/Other.dll": {} } }
                    }
                  },
                  "libraries": {
                    "Serilog/4.0.0": { "type": "package", "path": "serilog/4.0.0" },
                    "Tiny/1.0.0": { "type": "package", "path": "tiny/1.0.0" },
                    "Other/1.0.0": { "type": "project", "path": "../Other/Other.csproj" }
                  },
                  "packageFolders": { "{{nuget}}/": {} }
                }
                """);
        var resolver = new PackageReferenceResolver(fs, InMemoryFileSystem.PathOf("nuget"));

        var result = resolver.Resolve(Project("net8.0", new PackageReference("Serilog", "4.0.0")));

        Assert.Equal([InMemoryFileSystem.PathOf("nuget/serilog/4.0.0/lib/net8.0/Serilog.dll")], result.AssemblyPaths);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Resolve_WithAssetsFile_ReturnsCSharpAnalyzersForTheBestRoslynVersion()
    {
        var nuget = InMemoryFileSystem.PathOf("nuget").Replace("\\", "\\\\", StringComparison.Ordinal);
        var fs = new InMemoryFileSystem()
            .Add("nuget/logging/1.0.0/lib/net8.0/Logging.dll")
            .Add("nuget/logging/1.0.0/analyzers/dotnet/roslyn3.11/cs/Logging.Generators.dll")
            .Add("nuget/logging/1.0.0/analyzers/dotnet/roslyn4.4/cs/Logging.Generators.dll")
            .Add("nuget/logging/1.0.0/analyzers/dotnet/roslyn99.0/cs/Logging.Generators.dll")
            .Add("nuget/plain/1.0.0/analyzers/dotnet/cs/Plain.Analyzers.dll")
            .Add("nuget/plain/1.0.0/analyzers/dotnet/vb/Plain.Vb.dll")
            .Add("p/obj/project.assets.json", $$"""
                {
                  "targets": { "net8.0": {
                    "Logging/1.0.0": { "type": "package", "compile": { "lib/net8.0/Logging.dll": {} } },
                    "Plain/1.0.0": { "type": "package" }
                  } },
                  "libraries": {
                    "Logging/1.0.0": { "type": "package", "path": "logging/1.0.0" },
                    "Plain/1.0.0": { "type": "package", "path": "plain/1.0.0" }
                  },
                  "packageFolders": { "{{nuget}}/": {} }
                }
                """);

        var result = new PackageReferenceResolver(fs, InMemoryFileSystem.PathOf("nuget")).Resolve(Project("net8.0"));

        Assert.Equal(
            new[] { "nuget/logging/1.0.0/analyzers/dotnet/roslyn4.4/cs/Logging.Generators.dll", "nuget/plain/1.0.0/analyzers/dotnet/cs/Plain.Analyzers.dll" }.Select(InMemoryFileSystem.PathOf),
            result.AnalyzerPaths);
    }

    [Fact]
    public void Resolve_WithoutAssetsFile_UsesGlobalPackagesFolderAndBestFramework()
    {
        var fs = new InMemoryFileSystem()
            .Add("nuget/newtonsoft.json/13.0.3/lib/net45/Newtonsoft.Json.dll")
            .Add("nuget/newtonsoft.json/13.0.3/lib/netstandard2.0/Newtonsoft.Json.dll")
            .Add("nuget/newtonsoft.json/13.0.3/lib/net6.0/Newtonsoft.Json.dll");
        var resolver = new PackageReferenceResolver(fs, InMemoryFileSystem.PathOf("nuget"));

        var result = resolver.Resolve(Project("net8.0", new PackageReference("Newtonsoft.Json", "13.0.3")));

        Assert.Equal([InMemoryFileSystem.PathOf("nuget/newtonsoft.json/13.0.3/lib/net6.0/Newtonsoft.Json.dll")], result.AssemblyPaths);
        Assert.Contains(result.Warnings, w => w.Contains("project.assets.json", StringComparison.Ordinal));
    }

    [Fact]
    public void Resolve_WithoutAssetsFile_ReportsPackagesThatAreNotInTheCache()
    {
        var resolver = new PackageReferenceResolver(new InMemoryFileSystem(), InMemoryFileSystem.PathOf("nuget"));

        var result = resolver.Resolve(Project("net8.0", new PackageReference("Missing", "1.0.0")));

        Assert.Empty(result.AssemblyPaths);
        Assert.Contains(result.Warnings, w => w.Contains("Missing", StringComparison.Ordinal));
    }
}
