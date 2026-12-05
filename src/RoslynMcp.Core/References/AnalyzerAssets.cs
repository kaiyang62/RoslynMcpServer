using Microsoft.CodeAnalysis;
using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.References;

/// <summary>
/// Picks the C# analyzer/generator assemblies from an <c>analyzers/dotnet</c> folder the way the SDK does:
/// when <c>roslynX.Y</c> folders exist, the highest version the hosted Roslyn supports wins.
/// </summary>
public static class AnalyzerAssets
{
    private static readonly Version s_hostRoslynVersion = typeof(Compilation).Assembly.GetName().Version ?? new Version(4, 0);

    public static IReadOnlyList<string> SelectCSharp(IFileSystem fileSystem, string analyzersDotnetDirectory)
    {
        if (!fileSystem.DirectoryExists(analyzersDotnetDirectory))
        {
            return [];
        }

        var versioned = fileSystem.EnumerateDirectories(analyzersDotnetDirectory)
            .Select(d => (Directory: d, Version: ParseRoslynFolder(Path.GetFileName(d))))
            .Where(d => d.Version is not null && d.Version <= s_hostRoslynVersion)
            .OrderByDescending(d => d.Version)
            .Select(d => d.Directory)
            .FirstOrDefault();

        var root = versioned ?? analyzersDotnetDirectory;
        return Dlls(fileSystem, root).Concat(Dlls(fileSystem, Path.Combine(root, "cs"))).ToArray();
    }

    private static IEnumerable<string> Dlls(IFileSystem fileSystem, string directory) =>
        fileSystem.EnumerateFiles(directory).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal);

    private static Version? ParseRoslynFolder(string name) =>
        name.StartsWith("roslyn", StringComparison.OrdinalIgnoreCase) && Version.TryParse(name[6..], out var version) ? version : null;
}
