using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>Asks each provider in turn; the first answer wins.</summary>
public sealed class FrameworkReferenceResolver(IEnumerable<IFrameworkReferenceProvider> providers) : IFrameworkReferenceResolver
{
    private readonly IFrameworkReferenceProvider[] _providers = providers.ToArray();

    public FrameworkReferences Resolve(ProjectDefinition project) =>
        _providers.Select(p => p.TryResolve(project)).FirstOrDefault(r => r is not null)
        ?? new FrameworkReferences([], "none", IsFallback: true);
}
