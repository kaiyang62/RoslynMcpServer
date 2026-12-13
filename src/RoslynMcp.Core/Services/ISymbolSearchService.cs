using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

public interface ISymbolSearchService
{
    /// <summary>Finds source declarations by substring or camel-case humps ("OSvc" finds "OrderService").</summary>
    Task<IReadOnlyList<SymbolSummary>> SearchAsync(string query, string? kind, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<SymbolSummary>> SearchAsync(string query, string? kind, SymbolOutput output, CancellationToken cancellationToken);
}
