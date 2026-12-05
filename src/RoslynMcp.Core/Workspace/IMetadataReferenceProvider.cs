using Microsoft.CodeAnalysis;

namespace RoslynMcp.Core.Workspace;

public interface IMetadataReferenceProvider
{
    /// <summary>
    /// Returns a reference for a managed assembly, or null when the file is missing or is not a managed
    /// assembly (reference-assembly folders also contain native DLLs).
    /// </summary>
    MetadataReference? TryGetReference(string assemblyPath);
}
