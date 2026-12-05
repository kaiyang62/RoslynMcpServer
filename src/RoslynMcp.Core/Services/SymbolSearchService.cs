using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

/// <inheritdoc cref="ISymbolSearchService"/>
public sealed class SymbolSearchService(ISolutionProvider solutionProvider) : ISymbolSearchService
{
    public async Task<IReadOnlyList<SymbolSummary>> SearchAsync(string query, string? kind, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var symbols = await SymbolFinder.FindSourceDeclarationsWithPatternAsync(solution, query.Trim(), SymbolFilter.TypeAndMember, cancellationToken).ConfigureAwait(false);

        return symbols
            .Where(s => MatchesKind(s, kind))
            .GroupBy(s => s.GetDocumentationCommentId() ?? s.ToDisplayString(), StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(s => Rank(s.Name, query))
            .ThenBy(s => s.Name.Length)
            .ThenBy(s => s.ToDisplayString(), StringComparer.Ordinal)
            .Take(Math.Max(1, limit))
            .Select(s => SymbolMapper.ToSummary(s, solution))
            .ToArray();
    }

    private static int Rank(string name, string query) =>
        name.Equals(query, StringComparison.Ordinal) ? 0
        : name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 1
        : name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 2
        : 3;

    private static bool MatchesKind(ISymbol symbol, string? kind) =>
        string.IsNullOrWhiteSpace(kind)
        || (kind.Equals("type", StringComparison.OrdinalIgnoreCase) && symbol is INamedTypeSymbol)
        || (kind.Equals("member", StringComparison.OrdinalIgnoreCase) && symbol is not INamedTypeSymbol)
        || SymbolMapper.GetKind(symbol).Equals(kind.Trim(), StringComparison.OrdinalIgnoreCase);
}
