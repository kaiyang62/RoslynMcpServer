using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

public interface IReferenceService
{
    Task<IReadOnlyList<SymbolReferences>> FindReferencesAsync(SymbolQuery query, int limit, CancellationToken cancellationToken);

    /// <param name="kinds">Only return references of these kinds (see <see cref="ReferenceClassifier"/>); null for all.</param>
    Task<IReadOnlyList<SymbolReferences>> FindReferencesAsync(SymbolQuery query, int limit, IReadOnlyCollection<string>? kinds, CancellationToken cancellationToken, int offset = 0, bool includeSource = true);

    /// <summary>Implementations of interfaces/interface members, derived classes, and overrides.</summary>
    Task<IReadOnlyList<SymbolSummary>> FindImplementationsAsync(SymbolQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<CallerInfo>> FindCallersAsync(SymbolQuery query, int limit, CancellationToken cancellationToken);

    Task<TypeHierarchy> GetTypeHierarchyAsync(SymbolQuery query, CancellationToken cancellationToken);
}
