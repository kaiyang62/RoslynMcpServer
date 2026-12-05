using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynMcp.Core.Workspace;

/// <summary>
/// Loads analyzer/generator assemblies into one load context per folder, so packages shipping different
/// versions of the same dependency do not clash. Roslyn and BCL assemblies resolve to the host's copies.
/// </summary>
public sealed class IsolatedAnalyzerReferenceProvider : IAnalyzerReferenceProvider
{
    private readonly ConcurrentDictionary<string, AnalyzerReference> _references = new(StringComparer.Ordinal);
    private readonly Loader _loader = new();

    public AnalyzerReference? TryGetReference(string analyzerPath) =>
        File.Exists(analyzerPath) ? _references.GetOrAdd(analyzerPath, path => new AnalyzerFileReference(path, _loader)) : null;

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        private readonly ConcurrentDictionary<string, FolderLoadContext> _contexts = new(StringComparer.Ordinal);

        public void AddDependencyLocation(string fullPath)
        {
            // Dependencies are resolved from the analyzer's own folder by FolderLoadContext.
        }

        public Assembly LoadFromPath(string fullPath)
        {
            var folder = Path.GetDirectoryName(fullPath)!;
            return _contexts.GetOrAdd(folder, f => new FolderLoadContext(f)).LoadFromAssemblyPath(fullPath);
        }
    }

    private sealed class FolderLoadContext(string folder) : AssemblyLoadContext($"analyzers:{folder}")
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var hosted = Default.Assemblies.FirstOrDefault(a => AssemblyName.ReferenceMatchesDefinition(assemblyName, a.GetName()) || a.GetName().Name == assemblyName.Name);
            if (hosted is not null)
            {
                return hosted;
            }

            var candidate = Path.Combine(folder, assemblyName.Name + ".dll");
            return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
        }
    }
}
