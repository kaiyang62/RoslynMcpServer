using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>Resolves .NET Standard 2.0 and lower from the NETStandard.Library package in the NuGet cache.</summary>
public sealed class NetStandardLibraryProvider(IFileSystem fileSystem, string nugetPackagesRoot) : IFrameworkReferenceProvider
{
    public FrameworkReferences? TryResolve(ProjectDefinition project)
    {
        if (project.TargetFramework.Family != TargetFrameworkFamily.NetStandard || project.TargetFramework.Version >= new Version(2, 1))
        {
            return null;
        }

        var packageRoot = Path.Combine(nugetPackagesRoot, "netstandard.library");
        var newest = fileSystem.EnumerateDirectories(packageRoot)
            .Where(d => Version.TryParse(Path.GetFileName(d), out _))
            .MaxBy(d => Version.Parse(Path.GetFileName(d)));
        if (newest is null)
        {
            return null;
        }

        var refDirectory = Path.Combine(newest, "build", "netstandard2.0", "ref");
        var dlls = fileSystem.EnumerateFiles(refDirectory).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        return dlls.Length == 0 ? null : new FrameworkReferences(dlls, "NETStandard.Library " + Path.GetFileName(newest));
    }
}
