using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

public sealed record SymbolOutput(string DetailLevel = "normal", bool? IncludeDocumentation = null, bool? IncludeSource = null, int Limit = 25, int Offset = 0)
{
    internal bool Compact => string.Equals(DetailLevel, "compact", StringComparison.OrdinalIgnoreCase);
    internal bool Full => string.Equals(DetailLevel, "full", StringComparison.OrdinalIgnoreCase);

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Limit);
        ArgumentOutOfRangeException.ThrowIfNegative(Offset);
        if (!Compact && !Full && !string.Equals(DetailLevel, "normal", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Use compact, normal or full.", nameof(DetailLevel));
        }
    }
}

public interface ISymbolNavigationService
{
    Task<IReadOnlyList<SymbolSummary>> GetDefinitionsAsync(SymbolQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<SymbolDetails>> GetSymbolInfoAsync(SymbolQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<SymbolDetails>> GetSymbolInfoAsync(SymbolQuery query, SymbolOutput output, CancellationToken cancellationToken);

    Task<IReadOnlyList<BatchSymbolResult>> BatchQueryAsync(string[] symbols, SymbolOutput output, CancellationToken cancellationToken);

    /// <summary>Returns the declaration source of the symbol only, so agents need not read whole files.</summary>
    Task<IReadOnlyList<SymbolSource>> GetSymbolSourceAsync(SymbolQuery query, CancellationToken cancellationToken);

    /// <summary>Members of a type (source or referenced assembly), optionally with inherited ones.</summary>
    Task<TypeMembers> GetTypeMembersAsync(SymbolQuery query, bool includeInherited, CancellationToken cancellationToken);

    Task<TypeMembers> GetTypeMembersAsync(SymbolQuery query, bool includeInherited, SymbolOutput output, CancellationToken cancellationToken);
}
