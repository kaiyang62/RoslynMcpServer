using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>Framework assemblies for a project, and where they came from.</summary>
public sealed record FrameworkReferences(IReadOnlyList<string> AssemblyPaths, string Source, bool IsFallback = false)
{
    /// <summary>Source generators and analyzers shipped with the framework (e.g. the regex generator).</summary>
    public IReadOnlyList<string> AnalyzerPaths { get; init; } = [];
}

/// <summary>
/// One strategy for locating a target framework's reference assemblies. Strategies are tried in order
/// (open/closed: add a provider rather than editing the resolver).
/// </summary>
public interface IFrameworkReferenceProvider
{
    /// <summary>Returns null when this provider does not handle the project's framework or cannot find it.</summary>
    FrameworkReferences? TryResolve(ProjectDefinition project);
}

public interface IFrameworkReferenceResolver
{
    FrameworkReferences Resolve(ProjectDefinition project);
}
