using Microsoft.CodeAnalysis;

namespace RoslynMcp.Core.Services;

public interface ISymbolResolver
{
    /// <summary>Returns every symbol matching the query, or throws <see cref="SymbolNotFoundException"/>.</summary>
    Task<IReadOnlyList<ISymbol>> ResolveAsync(Solution solution, SymbolQuery query, CancellationToken cancellationToken);
}
