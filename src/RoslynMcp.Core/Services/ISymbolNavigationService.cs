using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

public interface ISymbolNavigationService
{
    Task<IReadOnlyList<SymbolSummary>> GetDefinitionsAsync(SymbolQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<SymbolDetails>> GetSymbolInfoAsync(SymbolQuery query, CancellationToken cancellationToken);

    /// <summary>Returns the declaration source of the symbol only, so agents need not read whole files.</summary>
    Task<IReadOnlyList<SymbolSource>> GetSymbolSourceAsync(SymbolQuery query, CancellationToken cancellationToken);

    /// <summary>Members of a type (source or referenced assembly), optionally with inherited ones.</summary>
    Task<TypeMembers> GetTypeMembersAsync(SymbolQuery query, bool includeInherited, CancellationToken cancellationToken);
}
