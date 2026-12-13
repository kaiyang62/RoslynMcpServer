using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

/// <inheritdoc cref="IReferenceService"/>
public sealed class ReferenceService(ISolutionProvider solutionProvider, ISymbolResolver resolver) : IReferenceService
{
    public Task<IReadOnlyList<SymbolReferences>> FindReferencesAsync(SymbolQuery query, int limit, CancellationToken cancellationToken) =>
        FindReferencesAsync(query, limit, null, cancellationToken);

    public async Task<IReadOnlyList<SymbolReferences>> FindReferencesAsync(SymbolQuery query, int limit, IReadOnlyCollection<string>? kinds, CancellationToken cancellationToken, int offset = 0, bool includeSource = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var wanted = kinds is { Count: > 0 } ? ValidateKinds(kinds) : null;
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        var results = new List<SymbolReferences>();
        foreach (var symbol in symbols)
        {
            var referenced = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken).ConfigureAwait(false);
            var locations = referenced
                .SelectMany(r => r.Locations.Select(l => (Location: l.Location, l.IsImplicit, Symbol: r.Definition)))
                .Where(l => !l.IsImplicit && l.Location.IsInSource)
                .DistinctBy(l => (l.Location.SourceTree!.FilePath, l.Location.SourceSpan.Start))
                .OrderBy(l => l.Location.SourceTree!.FilePath, StringComparer.Ordinal)
                .ThenBy(l => l.Location.SourceSpan.Start)
                .Select(l => (l.Location, Kind: ReferenceClassifier.Classify(l.Location, l.Symbol)))
                .ToArray();
            var selected = wanted is null ? locations : locations.Where(l => wanted.Contains(l.Kind)).ToArray();

            results.Add(new SymbolReferences(
                SymbolMapper.ToSummary(symbol, solution),
                locations.Length,
                selected.Skip(offset).Take(Math.Max(1, limit)).Select(l => ToReference(l.Location, l.Kind, includeSource)).ToArray(),
                Truncated: selected.Length - offset > Math.Max(1, limit))
            {
                KindCounts = locations.GroupBy(l => l.Kind, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
            });
        }

        return results;
    }

    private static ClassifiedReference ToReference(Location location, string kind, bool includeSource)
    {
        var mapped = SymbolMapper.ToLocation(location, includeLineText: includeSource);
        return new ClassifiedReference(mapped.FilePath, mapped.Line, mapped.Column, mapped.EndLine, mapped.EndColumn, mapped.LineText, kind);
    }

    private static HashSet<string> ValidateKinds(IReadOnlyCollection<string> kinds)
    {
        var set = kinds.Select(k => k.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var unknown = set.Except(ReferenceClassifier.All).ToArray();
        return unknown.Length == 0
            ? set
            : throw new ArgumentException($"Unknown reference kind(s): {string.Join(", ", unknown)}. Use: {string.Join(", ", ReferenceClassifier.All)}.", nameof(kinds));
    }

    public async Task<IReadOnlyList<SymbolSummary>> FindImplementationsAsync(SymbolQuery query, CancellationToken cancellationToken)
    {
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        return await FindImplementationsAsync(solution, symbols, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<SymbolSummary[]> FindImplementationsAsync(Solution solution, IReadOnlyList<ISymbol> symbols, CancellationToken cancellationToken)
    {
        var found = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var symbol in symbols)
        {
            switch (symbol)
            {
                case INamedTypeSymbol { TypeKind: TypeKind.Interface } contract:
                    foreach (var implementation in await SymbolFinder.FindImplementationsAsync(contract, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false))
                    {
                        found.Add(implementation);
                        found.UnionWith(await SymbolFinder.FindDerivedClassesAsync(implementation, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false));
                    }

                    break;
                case INamedTypeSymbol type:
                    found.UnionWith(await SymbolFinder.FindDerivedClassesAsync(type, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false));
                    break;
                default:
                    await AddMemberImplementationsAsync(symbol, solution, found, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        found.ExceptWith(symbols);
        return found
            .Select(s => SymbolMapper.ToSummary(s, solution))
            .OrderBy(s => s.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<IReadOnlyList<CallerInfo>> FindCallersAsync(SymbolQuery query, int limit, CancellationToken cancellationToken)
    {
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        var callSites = new Dictionary<ISymbol, (bool IsDirect, List<Location> Sites)>(SymbolEqualityComparer.Default);
        foreach (var symbol in symbols)
        {
            foreach (var caller in await SymbolFinder.FindCallersAsync(symbol, solution, cancellationToken).ConfigureAwait(false))
            {
                var member = ContainingMember(caller.CallingSymbol);
                var entry = callSites.TryGetValue(member, out var existing) ? existing : (IsDirect: false, Sites: new List<Location>());
                entry.Sites.AddRange(caller.Locations.Where(l => l.IsInSource));
                callSites[member] = (entry.IsDirect || caller.IsDirect, entry.Sites);
            }
        }

        return callSites
            .Select(kv => new CallerInfo(
                SymbolMapper.ToSummary(kv.Key, solution),
                kv.Value.IsDirect,
                kv.Value.Sites.DistinctBy(l => (l.SourceTree!.FilePath, l.SourceSpan.Start)).Select(l => SymbolMapper.ToLocation(l, includeLineText: true)).ToArray()))
            .OrderByDescending(c => c.IsDirect)
            .ThenBy(c => c.Caller.DisplayName, StringComparer.Ordinal)
            .Take(Math.Max(1, limit))
            .ToArray();
    }

    public async Task<TypeHierarchy> GetTypeHierarchyAsync(SymbolQuery query, CancellationToken cancellationToken)
    {
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        var type = symbols.Select(s => s as INamedTypeSymbol ?? s.ContainingType).FirstOrDefault(t => t is not null)
            ?? throw new SymbolNotFoundException($"'{query}' is not a type or a member of a type.");

        var bases = new List<INamedTypeSymbol>();
        for (var current = type.BaseType; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            bases.Add(current);
        }

        var derived = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        if (type.TypeKind == TypeKind.Interface)
        {
            derived.UnionWith(await SymbolFinder.FindDerivedInterfacesAsync(type, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false));
            derived.UnionWith(await SymbolFinder.FindImplementationsAsync(type, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false));
        }
        else
        {
            derived.UnionWith(await SymbolFinder.FindDerivedClassesAsync(type, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false));
        }

        ClosedHierarchy? closed = null;
        if (type.IsClosed)
        {
            var info = type.GetClosedDerivedTypeInfo(cancellationToken);
            closed = new ClosedHierarchy(info.ClosedDerivedTypes.Select(t => t.ToDisplayString()).Order(StringComparer.Ordinal).ToArray(), info.IsComplete);
        }

        SymbolSummary Map(ISymbol s) => SymbolMapper.ToSummary(s, solution);
        return new TypeHierarchy(
            Map(type),
            bases.Select(Map).ToArray(),
            type.AllInterfaces.Select(Map).ToArray(),
            derived.Select(Map).OrderBy(s => s.DisplayName, StringComparer.Ordinal).ToArray())
        {
            ClosedHierarchy = closed,
        };
    }

    private static async Task AddMemberImplementationsAsync(ISymbol member, Solution solution, HashSet<ISymbol> found, CancellationToken cancellationToken)
    {
        var pending = new Queue<ISymbol>([member]);
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }

            if (current.ContainingType?.TypeKind == TypeKind.Interface)
            {
                foreach (var implementation in await SymbolFinder.FindImplementationsAsync(current, solution, cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    found.Add(implementation);
                    pending.Enqueue(implementation);
                }
            }

            if (current.IsAbstract || current.IsVirtual || current.IsOverride)
            {
                foreach (var @override in await SymbolFinder.FindOverridesAsync(current, solution, cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    found.Add(@override);
                    pending.Enqueue(@override);
                }
            }
        }
    }

    /// <summary>Lambdas and local functions are reported as the member that contains them.</summary>
    internal static ISymbol ContainingMember(ISymbol symbol)
    {
        var current = symbol;
        while (current is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } && current.ContainingSymbol is not null)
        {
            current = current.ContainingSymbol;
        }

        return current;
    }

    private async Task<(Solution Solution, IReadOnlyList<ISymbol> Symbols)> ResolveAsync(SymbolQuery query, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        return (solution, await resolver.ResolveAsync(solution, query, cancellationToken).ConfigureAwait(false));
    }
}
