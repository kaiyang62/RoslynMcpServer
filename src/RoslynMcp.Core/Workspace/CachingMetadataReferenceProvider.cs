using System.Collections.Concurrent;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace RoslynMcp.Core.Workspace;

/// <summary>
/// Shares one <see cref="MetadataReference"/> per file across projects and reloads, skips files that are not
/// managed assemblies, and attaches the XML documentation file next to the assembly when present.
/// </summary>
public sealed class CachingMetadataReferenceProvider : IMetadataReferenceProvider
{
    private readonly ConcurrentDictionary<(string Path, DateTime Stamp), MetadataReference?> _cache = new();

    public MetadataReference? TryGetReference(string assemblyPath)
    {
        if (!File.Exists(assemblyPath))
        {
            return null;
        }

        return _cache.GetOrAdd((assemblyPath, File.GetLastWriteTimeUtc(assemblyPath)), key =>
        {
            if (!IsManagedAssembly(key.Path))
            {
                return null;
            }

            var xml = Path.ChangeExtension(key.Path, ".xml");
            var documentation = File.Exists(xml) ? XmlDocumentationProvider.CreateFromFile(xml) : null;
            return MetadataReference.CreateFromFile(key.Path, documentation: documentation);
        });
    }

    private static bool IsManagedAssembly(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new PEReader(stream);
            return reader.HasMetadata && reader.GetMetadataReader().IsAssembly;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
