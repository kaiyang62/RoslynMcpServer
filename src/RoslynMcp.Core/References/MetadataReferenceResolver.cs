using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>
/// Combines framework, package and HintPath assemblies. When two files share a name the first wins,
/// in that order, so a HintPath copy of a framework assembly does not cause ambiguities.
/// </summary>
public sealed class MetadataReferenceResolver(
    IFileSystem fileSystem,
    IFrameworkReferenceResolver frameworkResolver,
    IPackageReferenceResolver packageResolver,
    ISdkAnalyzerProvider? sdkAnalyzers = null) : IMetadataReferenceResolver
{
    public ResolvedReferences Resolve(LoadedProject project)
    {
        var definition = project.Definition;
        var warnings = new List<string>();
        var byFileName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();

        void Add(string path)
        {
            if (byFileName.TryAdd(Path.GetFileNameWithoutExtension(path), path))
            {
                ordered.Add(path);
            }
        }

        var framework = frameworkResolver.Resolve(definition);
        if (framework.IsFallback)
        {
            warnings.Add($"{definition.Name}: reference assemblies for {definition.TargetFramework} were not found; using {framework.Source}. Install the targeting pack or the Microsoft.NETFramework.ReferenceAssemblies package for exact results.");
        }

        framework.AssemblyPaths.ToList().ForEach(Add);

        var packages = packageResolver.Resolve(definition);
        warnings.AddRange(packages.Warnings);
        packages.AssemblyPaths.ToList().ForEach(Add);

        foreach (var reference in project.AssemblyReferences)
        {
            if (byFileName.ContainsKey(reference.Name))
            {
                continue;
            }

            if (reference.HintPath is null)
            {
                warnings.Add($"{definition.Name}: reference '{reference.Name}' has no HintPath and is not part of {definition.TargetFramework}; it was skipped.");
            }
            else if (fileSystem.FileExists(reference.HintPath))
            {
                Add(reference.HintPath);
            }
            else
            {
                warnings.Add($"{definition.Name}: HintPath for '{reference.Name}' does not exist: {reference.HintPath}");
            }
        }

        // A package generator replaces the framework copy of the same generator (e.g. System.Text.Json),
        // as the SDK's conflict resolution would; otherwise both would emit the same source.
        var analyzers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var analyzer in framework.AnalyzerPaths.Concat(packages.AnalyzerPaths).Where(a => OptInGenerators.IsAllowed(a, definition)))
        {
            analyzers[Path.GetFileName(analyzer)] = analyzer;
        }

        // The SDK's .NET analyzers; a package of the same name (Microsoft.CodeAnalysis.NetAnalyzers) wins.
        var sdk = sdkAnalyzers?.Resolve(definition) ?? SdkAnalyzers.None;
        foreach (var analyzer in sdk.AnalyzerPaths)
        {
            analyzers.TryAdd(Path.GetFileName(analyzer), analyzer);
        }

        return new ResolvedReferences(ordered, framework.Source, warnings)
        {
            AnalyzerPaths = analyzers.Values.ToArray(),
            GlobalAnalyzerConfigPaths = sdk.GlobalConfigPaths,
        };
    }
}
