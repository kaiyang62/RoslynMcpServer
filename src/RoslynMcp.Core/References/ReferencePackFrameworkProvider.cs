using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>
/// Resolves .NET (Core) and .NET Standard 2.1 from the SDK's targeting packs:
/// <c>{dotnet}/packs/Microsoft.NETCore.App.Ref/{version}/ref/net8.0</c>, plus ASP.NET Core and
/// Windows Desktop packs when the project references those shared frameworks.
/// </summary>
public sealed class ReferencePackFrameworkProvider(IFileSystem fileSystem, string dotnetRoot) : IFrameworkReferenceProvider
{
    public FrameworkReferences? TryResolve(ProjectDefinition project)
    {
        var framework = project.TargetFramework;
        if (framework.Family == TargetFrameworkFamily.NetStandard && framework.Version >= new Version(2, 1))
        {
            return ResolvePack("NETStandard.Library.Ref", framework) is { } standard
                ? new FrameworkReferences(standard.Paths, standard.Source) { AnalyzerPaths = standard.Analyzers }
                : null;
        }

        if (framework.Family != TargetFrameworkFamily.NetCore)
        {
            return null;
        }

        var core = ResolvePack("Microsoft.NETCore.App.Ref", framework);
        if (core is null)
        {
            return null;
        }

        var paths = new List<string>(core.Value.Paths);
        var analyzers = new List<string>(core.Value.Analyzers);
        foreach (var shared in project.FrameworkReferences.Where(f => !f.Equals("Microsoft.NETCore.App", StringComparison.OrdinalIgnoreCase)))
        {
            if (ResolvePack(shared + ".Ref", framework) is { } extra)
            {
                paths.AddRange(extra.Paths);
                analyzers.AddRange(extra.Analyzers);
            }
        }

        return new FrameworkReferences(paths, core.Value.Source) { AnalyzerPaths = analyzers };
    }

    private (IReadOnlyList<string> Paths, string Source, IReadOnlyList<string> Analyzers)? ResolvePack(string packName, TargetFramework framework)
    {
        var packDirectory = Path.Combine(dotnetRoot, "packs", packName);
        var versions = fileSystem.EnumerateDirectories(packDirectory)
            .Select(d => (Directory: d, Version: ParseVersion(Path.GetFileName(d))))
            .Where(v => v.Version is not null)
            .OrderBy(v => v.Version)
            .ToArray();
        if (versions.Length == 0)
        {
            return null;
        }

        var target = framework.Version;
        var chosen = versions.LastOrDefault(v => v.Version!.Major == target.Major && v.Version.Minor == target.Minor);
        chosen = chosen.Directory is not null ? chosen : versions.FirstOrDefault(v => v.Version > target);
        chosen = chosen.Directory is not null ? chosen : versions[^1];

        var refRoot = Path.Combine(chosen.Directory, "ref");
        var folders = fileSystem.EnumerateDirectories(refRoot).Select(Path.GetFileName).OfType<string>().ToArray();
        var best = FrameworkCompatibility.SelectBest(framework, folders)
            ?? folders.OrderByDescending(f => TargetFramework.Parse(f).Version).FirstOrDefault();
        if (best is null)
        {
            return null;
        }

        var dlls = fileSystem.EnumerateFiles(Path.Combine(refRoot, best))
            .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var analyzers = AnalyzerAssets.SelectCSharp(fileSystem, Path.Combine(chosen.Directory, "analyzers", "dotnet"));
        return dlls.Length == 0 ? null : (dlls, $"{packName} {Path.GetFileName(chosen.Directory)}", analyzers);
    }

    private static Version? ParseVersion(string name) =>
        Version.TryParse(name.Split('-')[0], out var version) ? version : null;
}
