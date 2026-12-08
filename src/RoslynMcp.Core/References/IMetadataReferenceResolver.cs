using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>Every assembly a project compiles against, with a note on how the framework was found.</summary>
public sealed record ResolvedReferences(IReadOnlyList<string> AssemblyPaths, string FrameworkSource, IReadOnlyList<string> Warnings)
{
    /// <summary>Analyzer assemblies; their source generators run when compilations are created.</summary>
    public IReadOnlyList<string> AnalyzerPaths { get; init; } = [];

    /// <summary>Global analyzer config files the SDK adds (e.g. the AnalysisLevel rule set).</summary>
    public IReadOnlyList<string> GlobalAnalyzerConfigPaths { get; init; } = [];
}

public interface IMetadataReferenceResolver
{
    ResolvedReferences Resolve(LoadedProject project);
}
