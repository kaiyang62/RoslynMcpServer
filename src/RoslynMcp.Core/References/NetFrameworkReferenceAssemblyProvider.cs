using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>
/// Resolves .NET Framework reference assemblies from, in order: installed targeting packs
/// (Windows "Reference Assemblies" or Mono "*-api" folders) and the
/// Microsoft.NETFramework.ReferenceAssemblies.* packages in the NuGet cache. Works on any OS.
/// </summary>
public sealed class NetFrameworkReferenceAssemblyProvider(
    IFileSystem fileSystem,
    IReadOnlyList<string> frameworkRoots,
    string nugetPackagesRoot) : IFrameworkReferenceProvider
{
    private const string NuGetPackagePrefix = "microsoft.netframework.referenceassemblies.net";

    public FrameworkReferences? TryResolve(ProjectDefinition project)
    {
        var framework = project.TargetFramework;
        if (framework.Family != TargetFrameworkFamily.NetFramework)
        {
            return null;
        }

        var candidates = InstalledCandidates().Concat(NuGetCandidates())
            .Where(c => fileSystem.FileExists(Path.Combine(c.Directory, "mscorlib.dll")))
            .ToArray();
        var chosen = candidates.FirstOrDefault(c => c.Version == framework.Version);
        chosen = chosen.Directory is not null ? chosen : candidates.Where(c => c.Version > framework.Version).OrderBy(c => c.Version).FirstOrDefault();
        chosen = chosen.Directory is not null ? chosen : candidates.Where(c => c.Version < framework.Version).OrderByDescending(c => c.Version).FirstOrDefault();
        if (chosen.Directory is null)
        {
            return null;
        }

        var dlls = Dlls(chosen.Directory).Concat(Dlls(Path.Combine(chosen.Directory, "Facades"))).ToArray();
        return dlls.Length == 0 ? null : new FrameworkReferences(dlls, chosen.Directory);
    }

    private IEnumerable<(string Directory, Version Version)> InstalledCandidates() =>
        frameworkRoots
            .SelectMany(fileSystem.EnumerateDirectories)
            .Select(d => (Directory: d, Version: ParseFolderVersion(Path.GetFileName(d))))
            .Where(c => c.Version is not null)
            .Select(c => (c.Directory, c.Version!));

    private IEnumerable<(string Directory, Version Version)> NuGetCandidates() =>
        fileSystem.EnumerateDirectories(nugetPackagesRoot)
            .Where(d => Path.GetFileName(d).StartsWith(NuGetPackagePrefix, StringComparison.OrdinalIgnoreCase))
            .SelectMany(fileSystem.EnumerateDirectories)
            .SelectMany(packageVersion => fileSystem.EnumerateDirectories(Path.Combine(packageVersion, "build", ".NETFramework")))
            .Select(d => (Directory: d, Version: ParseFolderVersion(Path.GetFileName(d))))
            .Where(c => c.Version is not null)
            .Select(c => (c.Directory, c.Version!));

    private IEnumerable<string> Dlls(string directory) =>
        fileSystem.EnumerateFiles(directory).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal);

    /// <summary>Parses "v4.7.2" (Windows/NuGet) and "4.7.2-api" (Mono).</summary>
    private static Version? ParseFolderVersion(string name)
    {
        var text = name.EndsWith("-api", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name.StartsWith('v') ? name[1..] : null;
        return text is not null && Version.TryParse(text, out var version) && version.Major == 4 ? version : null;
    }
}
