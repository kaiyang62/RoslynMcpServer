using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;

namespace RoslynMcp.IntegrationTests.Infrastructure;

internal static class TestAssets
{
    private static string Metadata(string key) =>
        typeof(TestAssets).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;

    public static string Directory => Path.GetFullPath(Metadata("TestAssetsDirectory"));

    public static string ServerAssemblyPath => Path.GetFullPath(Metadata("ServerAssemblyPath"));

    /// <summary>
    /// Copies MixedSolution to a fresh temporary folder (tests may edit files) and compiles lib/ThirdParty.dll,
    /// the third-party binary Legacy.App references by HintPath.
    /// </summary>
    public static string CopyMixedSolution()
    {
        var target = CopyAsset("MixedSolution");
        EmitLibrary(Path.Combine(target, "lib", "ThirdParty.dll"), "ThirdParty", """
            namespace ThirdParty
            {
                /// <summary>Formats numbers.</summary>
                public class Formatter
                {
                    public string Format(int value) { return "#" + value; }
                }
            }
            """);
        return target;
    }

    /// <summary>Copies MultiRepo (two repositories referencing each other) and compiles RepoA's packages.config package.</summary>
    public static string CopyMultiRepo()
    {
        var target = CopyAsset("MultiRepo");
        EmitLibrary(Path.Combine(target, "RepoA", "packages", "Vendor.1.0.0", "lib", "net45", "Vendor.dll"), "Vendor", """
            namespace Vendor
            {
                public class Widget
                {
                    public string Wrap(string text) { return "<" + text + ">"; }
                }
            }
            """);
        return target;
    }

    private static string CopyAsset(string name)
    {
        var target = Path.Combine(Path.GetTempPath(), "roslyn-mcp-tests", Guid.NewGuid().ToString("N"));
        CopyDirectory(Path.Combine(Directory, name), target);
        File.Copy(Path.Combine(Directory, "Directory.Build.props"), Path.Combine(target, "Directory.Build.props"));
        return target;
    }

    public static void DeleteQuietly(string directory)
    {
        try
        {
            System.IO.Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the OS temp folder is cleaned eventually.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort, as above.
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        System.IO.Directory.CreateDirectory(target);
        foreach (var file in System.IO.Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    /// <summary>Compiles a small .NET Framework 4.5 library against the same reference assemblies the server would use.</summary>
    internal static void EmitLibrary(string outputPath, string assemblyName, string source, IFrameworkReferenceResolver? frameworkResolver = null)
    {
        var environment = ReferenceEnvironment.Detect();
        var fileSystem = new RoslynMcp.Core.IO.PhysicalFileSystem();
        var project = new ProjectDefinition
        {
            FilePath = Path.Combine(Path.GetDirectoryName(outputPath)!, assemblyName + ".csproj"),
            Style = ProjectStyle.Legacy,
            AssemblyName = assemblyName,
            TargetFrameworks = [TargetFramework.Parse("net45")],
        };
        frameworkResolver ??= new FrameworkReferenceResolver(environment.CreateFrameworkProviders(fileSystem));
        var framework = frameworkResolver.Resolve(project);
        if (framework.IsFallback)
        {
            throw new InvalidOperationException(
                $"Cannot build {assemblyName}.dll: reference assemblies for {project.TargetFramework} were not found. " +
                "Install a .NET Framework targeting pack, Mono reference assemblies, or a Microsoft.NETFramework.ReferenceAssemblies package.");
        }

        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source)],
            framework.AssemblyPaths.Select(new RoslynMcp.Core.Workspace.CachingMetadataReferenceProvider().TryGetReference).OfType<MetadataReference>(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var result = compilation.Emit(outputPath);
        if (!result.Success)
        {
            throw new InvalidOperationException($"Could not build {assemblyName}.dll: " + string.Join(Environment.NewLine, result.Diagnostics));
        }
    }
}
