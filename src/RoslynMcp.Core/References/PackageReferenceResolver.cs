using System.Text.Json;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>
/// Resolves NuGet compile assets. Prefers obj/project.assets.json written by a previous restore
/// (exact and transitive); otherwise falls back to direct PackageReferences found in the global
/// packages folder. Never runs a restore.
/// </summary>
public sealed class PackageReferenceResolver(IFileSystem fileSystem, string nugetPackagesRoot) : IPackageReferenceResolver
{
    public PackageAssemblies Resolve(ProjectDefinition project)
    {
        var assetsPath = project.GetProperty("ProjectAssetsFile") is { Length: > 0 } explicitPath
            ? PathUtilities.ToFullPath(project.Directory, explicitPath)
            : PathUtilities.ToFullPath(project.Directory, Path.Combine(project.GetProperty("BaseIntermediateOutputPath") is { Length: > 0 } obj ? obj : "obj", "project.assets.json"));

        if (fileSystem.FileExists(assetsPath))
        {
            try
            {
                return ResolveFromAssets(project, assetsPath);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                var fallback = ResolveFromCache(project);
                return fallback with { Warnings = [$"Could not read {assetsPath}: {ex.Message}", .. fallback.Warnings] };
            }
        }

        if (project.PackageReferences.Count == 0)
        {
            return new PackageAssemblies([], []);
        }

        var result = ResolveFromCache(project);
        return result with
        {
            Warnings = [$"{project.Name}: project.assets.json not found; only direct packages were resolved from the NuGet cache. Run 'dotnet restore' to include transitive packages.", .. result.Warnings],
        };
    }

    private PackageAssemblies ResolveFromAssets(ProjectDefinition project, string assetsPath)
    {
        using var json = JsonDocument.Parse(fileSystem.ReadAllText(assetsPath));
        var root = json.RootElement;
        var folders = root.TryGetProperty("packageFolders", out var packageFolders)
            ? packageFolders.EnumerateObject().Select(p => p.Name).ToArray()
            : [nugetPackagesRoot];
        var libraries = root.GetProperty("libraries");
        var target = SelectTarget(root.GetProperty("targets"), project.TargetFramework);
        if (target is null)
        {
            return new PackageAssemblies([], [$"{project.Name}: {assetsPath} has no target for {project.TargetFramework}."]);
        }

        var paths = new List<string>();
        var analyzers = new List<string>();
        var warnings = new List<string>();
        foreach (var library in target.Value.EnumerateObject())
        {
            if (!library.Value.TryGetProperty("type", out var type) || type.GetString() != "package"
                || !libraries.TryGetProperty(library.Name, out var info) || !info.TryGetProperty("path", out var relative))
            {
                continue;
            }

            var packageDirectory = folders
                .Select(folder => PathUtilities.ToFullPath(folder, relative.GetString()!))
                .FirstOrDefault(fileSystem.DirectoryExists);
            if (packageDirectory is not null)
            {
                analyzers.AddRange(AnalyzerAssets.SelectCSharp(fileSystem, Path.Combine(packageDirectory, "analyzers", "dotnet")));
            }

            if (!library.Value.TryGetProperty("compile", out var compile))
            {
                continue;
            }

            foreach (var asset in compile.EnumerateObject().Select(a => a.Name).Where(a => a.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
            {
                var resolved = folders
                    .Select(folder => PathUtilities.ToFullPath(folder, Path.Combine(relative.GetString()!, asset)))
                    .FirstOrDefault(fileSystem.FileExists);
                if (resolved is null)
                {
                    warnings.Add($"{project.Name}: package asset {library.Name}/{asset} is missing from the NuGet cache.");
                }
                else
                {
                    paths.Add(resolved);
                }
            }
        }

        return new PackageAssemblies(paths, warnings) { AnalyzerPaths = analyzers };
    }

    private static JsonElement? SelectTarget(JsonElement targets, TargetFramework framework)
    {
        var longName = framework.Family switch
        {
            TargetFrameworkFamily.NetFramework => ".NETFramework,Version=v" + framework.Version,
            TargetFrameworkFamily.NetStandard => ".NETStandard,Version=v" + framework.Version,
            _ => ".NETCoreApp,Version=v" + framework.Version,
        };

        var all = targets.EnumerateObject().ToArray();
        var match = all.FirstOrDefault(t => Matches(t.Name, framework.Moniker) || Matches(t.Name, longName));
        if (match.Value.ValueKind == JsonValueKind.Undefined)
        {
            match = all.FirstOrDefault(t => !t.Name.Contains('/', StringComparison.Ordinal));
        }

        return match.Value.ValueKind == JsonValueKind.Undefined ? null : match.Value;
    }

    private static bool Matches(string targetName, string framework) =>
        string.Equals(targetName, framework, StringComparison.OrdinalIgnoreCase)
        || targetName.StartsWith(framework + "/", StringComparison.OrdinalIgnoreCase);

    private PackageAssemblies ResolveFromCache(ProjectDefinition project)
    {
        var paths = new List<string>();
        var analyzers = new List<string>();
        var warnings = new List<string>();
        foreach (var package in project.PackageReferences)
        {
            var packageDirectory = Path.Combine(nugetPackagesRoot, package.Id.ToLowerInvariant());
            var versionDirectory = SelectVersion(packageDirectory, package.Version);
            if (versionDirectory is null)
            {
                warnings.Add($"{project.Name}: package {package.Id} {package.Version} was not found in {nugetPackagesRoot}.");
                continue;
            }

            var assemblies = SelectAssets(versionDirectory, "ref", project.TargetFramework) ?? SelectAssets(versionDirectory, "lib", project.TargetFramework) ?? [];
            paths.AddRange(assemblies);
            analyzers.AddRange(AnalyzerAssets.SelectCSharp(fileSystem, Path.Combine(versionDirectory, "analyzers", "dotnet")));
        }

        return new PackageAssemblies(paths, warnings) { AnalyzerPaths = analyzers };
    }

    private string? SelectVersion(string packageDirectory, string? requested)
    {
        var versions = fileSystem.EnumerateDirectories(packageDirectory).ToArray();
        var exact = requested is null ? null : versions.FirstOrDefault(v => string.Equals(Path.GetFileName(v), requested.Trim('[', ']', '(', ')'), StringComparison.OrdinalIgnoreCase));
        return exact ?? versions.MaxBy(v => Version.TryParse(Path.GetFileName(v).Split('-')[0], out var parsed) ? parsed : new Version(0, 0));
    }

    private string[]? SelectAssets(string versionDirectory, string kind, TargetFramework framework)
    {
        var root = Path.Combine(versionDirectory, kind);
        var folders = fileSystem.EnumerateDirectories(root).Select(Path.GetFileName).OfType<string>().ToArray();
        var best = FrameworkCompatibility.SelectBest(framework, folders);
        if (best is null)
        {
            return null;
        }

        var dlls = fileSystem.EnumerateFiles(Path.Combine(root, best)).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        return dlls.Length == 0 ? null : dlls;
    }
}
