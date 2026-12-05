using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

public interface IReferenceService
{
    Task<IReadOnlyList<SymbolReferences>> FindReferencesAsync(SymbolQuery query, int limit, CancellationToken cancellationToken);

    /// <summary>Implementations of interfaces/interface members, derived classes, and overrides.</summary>
    Task<IReadOnlyList<SymbolSummary>> FindImplementationsAsync(SymbolQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<CallerInfo>> FindCallersAsync(SymbolQuery query, int limit, CancellationToken cancellationToken);

    Task<TypeHierarchy> GetTypeHierarchyAsync(SymbolQuery query, CancellationToken cancellationToken);
}
