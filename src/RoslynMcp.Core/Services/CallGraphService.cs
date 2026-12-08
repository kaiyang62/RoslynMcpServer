using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

/// <param name="Direction">"outgoing" (what it calls) or "incoming" (who calls it).</param>
/// <param name="Depth">How many hops to follow (1 = direct calls only).</param>
/// <param name="IncludeExternal">Outgoing: also list calls into framework/NuGet code (never expanded).</param>
/// <param name="MaxNodes">Stop after this many nodes.</param>
public sealed record CallGraphRequest(string Direction = "outgoing", int Depth = 3, bool IncludeExternal = false, int MaxNodes = 150);

public interface ICallGraphService
{
    Task<IReadOnlyList<CallGraph>> GetCallGraphAsync(SymbolQuery query, CallGraphRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Multi-hop call trees. Calls through an interface or abstract/virtual member continue into its implementations
/// (outgoing), and callers of the interface/base member a method implements are included (incoming), so dependency-
/// injected code can be followed end to end.
/// </summary>
public sealed class CallGraphService(ISolutionProvider solutionProvider, ISymbolResolver resolver) : ICallGraphService
{
    private const string NoteRecursive = "recursive";
    private const string NoteSeen = "shown above";
    private const string NoteImplementation = "implementation";
    private const string NoteExternal = "external";

    public async Task<IReadOnlyList<CallGraph>> GetCallGraphAsync(SymbolQuery query, CallGraphRequest request, CancellationToken cancellationToken)
    {
        var outgoing = request.Direction.Trim().ToUpperInvariant() switch
        {
            "OUTGOING" or "CALLEES" or "OUT" => true,
            "INCOMING" or "CALLERS" or "IN" => false,
            _ => throw new ArgumentException($"Unknown direction '{request.Direction}'. Use outgoing or incoming.", nameof(request)),
        };
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var symbols = await resolver.ResolveAsync(solution, query, cancellationToken).ConfigureAwait(false);
        var depth = Math.Clamp(request.Depth, 1, 10);
        var graphs = new List<CallGraph>();
        foreach (var symbol in symbols.Where(s => s is IMethodSymbol or IPropertySymbol or IEventSymbol))
        {
            var walker = new Walker(solution, request with { Depth = depth, MaxNodes = Math.Max(1, request.MaxNodes) }, outgoing, cancellationToken);
            var children = await walker.ExpandAsync(symbol, 1, [Key(symbol)]).ConfigureAwait(false);
            graphs.Add(new CallGraph(SymbolMapper.ToSummary(symbol, solution), outgoing ? "outgoing" : "incoming", depth, walker.NodeCount, walker.Truncated, children));
        }

        return graphs.Count > 0
            ? graphs
            : throw new SymbolNotFoundException($"'{query}' is not a method, property or event; call graphs start from a member.");
    }

    /// <summary>Auto-properties and record parameters only store a value: listing them would drown the real calls.</summary>
    private static bool IsAutoProperty(ISymbol symbol) =>
        symbol is IPropertySymbol { IsAbstract: false, ContainingType.TypeKind: not TypeKind.Interface } property
        && property.DeclaringSyntaxReferences.Length > 0
        && property.DeclaringSyntaxReferences.All(r => r.GetSyntax() switch
        {
            Microsoft.CodeAnalysis.CSharp.Syntax.ParameterSyntax => true,
            Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax declaration => declaration.ExpressionBody is null
                && declaration.AccessorList?.Accessors.All(a => a.Body is null && a.ExpressionBody is null) == true,
            _ => false,
        });

    private static string Key(ISymbol symbol) => symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString();

    private static ISymbol Normalize(ISymbol symbol)
    {
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced })
        {
            symbol = reduced;
        }

        if (symbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol or IEventSymbol } accessor)
        {
            symbol = accessor.AssociatedSymbol!;
        }

        return symbol.OriginalDefinition;
    }

    /// <summary>Lambdas and local functions are reported as the member that contains them.</summary>
    private static ISymbol ContainingMember(ISymbol symbol)
    {
        var current = symbol;
        while (current is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } && current.ContainingSymbol is not null)
        {
            current = current.ContainingSymbol;
        }

        return current;
    }

    private sealed class Walker(Solution solution, CallGraphRequest request, bool outgoing, CancellationToken cancellationToken)
    {
        private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);

        public int NodeCount { get; private set; }

        public bool Truncated { get; private set; }

        public async Task<IReadOnlyList<CallGraphNode>> ExpandAsync(ISymbol symbol, int level, HashSet<string> path)
        {
            var edges = outgoing ? await CalleesAsync(symbol).ConfigureAwait(false) : await CallersAsync(symbol).ConfigureAwait(false);
            var nodes = new List<CallGraphNode>();
            foreach (var (target, site, note) in edges)
            {
                if (NodeCount >= request.MaxNodes)
                {
                    Truncated = true;
                    break;
                }

                NodeCount++;
                var key = Key(target);
                var isExternal = !target.Locations.Any(l => l.IsInSource);
                string? finalNote = note;
                IReadOnlyList<CallGraphNode> children = [];
                if (isExternal)
                {
                    finalNote ??= NoteExternal;
                }
                else if (path.Contains(key))
                {
                    finalNote = NoteRecursive;
                }
                else if (!_expanded.Add(key))
                {
                    finalNote ??= NoteSeen;
                }
                else if (level < request.Depth)
                {
                    children = await ExpandAsync(target, level + 1, [.. path, key]).ConfigureAwait(false);
                }

                nodes.Add(ToNode(target, site, finalNote, children));
            }

            return nodes;
        }

        private static CallGraphNode ToNode(ISymbol symbol, Location? site, string? note, IReadOnlyList<CallGraphNode> children)
        {
            var declaration = symbol.Locations.FirstOrDefault(l => l.IsInSource);
            var declared = declaration is null ? null : SymbolMapper.ToLocation(declaration);
            var call = site is { IsInSource: true } ? SymbolMapper.ToLocation(site, includeLineText: true) : null;
            return new CallGraphNode(
                symbol.ToDisplayString(),
                SymbolMapper.GetKind(symbol),
                declared?.FilePath,
                declared?.Line,
                call?.FilePath,
                call?.Line,
                call?.LineText,
                note,
                children);
        }

        /// <summary>Members called from the symbol's bodies, in source order; interface/abstract members lead to their implementations.</summary>
        private async Task<List<(ISymbol Target, Location? Site, string? Note)>> CalleesAsync(ISymbol symbol)
        {
            var result = new List<(ISymbol, Location?, string?)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var hasBody = false;
            foreach (var reference in symbol.DeclaringSyntaxReferences)
            {
                var syntax = await reference.GetSyntaxAsync(cancellationToken).ConfigureAwait(false);
                if (solution.GetDocument(reference.SyntaxTree) is not { } document)
                {
                    continue;
                }

                var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                var roots = model!.GetOperation(syntax, cancellationToken) is { } operation
                    ? [operation]
                    : syntax.DescendantNodes().Select(n => model.GetOperation(n, cancellationToken)).OfType<IOperation>().Where(o => o.Parent is null).ToArray();
                foreach (var root in roots)
                {
                    hasBody = true;
                    foreach (var call in root.DescendantsAndSelf())
                    {
                        ISymbol? target = call switch
                        {
                            IInvocationOperation invocation => invocation.TargetMethod,
                            IObjectCreationOperation { Constructor: { } constructor } => constructor,
                            IPropertyReferenceOperation property => property.Property,
                            IMethodReferenceOperation method => method.Method,
                            IEventReferenceOperation @event => @event.Event,
                            _ => null,
                        };
                        if (target is null || target is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
                        {
                            continue;
                        }

                        target = Normalize(target);
                        if (IsAutoProperty(target))
                        {
                            continue;
                        }

                        var isSource = target.Locations.Any(l => l.IsInSource);
                        if ((isSource || request.IncludeExternal) && seen.Add(Key(target)))
                        {
                            result.Add((target, call.Syntax.GetLocation(), null));
                        }
                    }
                }
            }

            if (!hasBody && (symbol.IsAbstract || symbol.IsVirtual || symbol.ContainingType?.TypeKind == TypeKind.Interface))
            {
                foreach (var implementation in await ImplementationsAsync(symbol).ConfigureAwait(false))
                {
                    result.Add((implementation, null, NoteImplementation));
                }
            }

            return result;
        }

        private async Task<IEnumerable<ISymbol>> ImplementationsAsync(ISymbol symbol)
        {
            var found = new List<ISymbol>();
            if (symbol.ContainingType?.TypeKind == TypeKind.Interface)
            {
                found.AddRange(await SymbolFinder.FindImplementationsAsync(symbol, solution, cancellationToken: cancellationToken).ConfigureAwait(false));
            }

            if (symbol.IsAbstract || symbol.IsVirtual)
            {
                found.AddRange(await SymbolFinder.FindOverridesAsync(symbol, solution, cancellationToken: cancellationToken).ConfigureAwait(false));
            }

            return found.Select(Normalize).DistinctBy(Key).Where(s => s.Locations.Any(l => l.IsInSource));
        }

        /// <summary>Callers of the symbol, and of the interface/base members it implements or overrides.</summary>
        private async Task<List<(ISymbol Target, Location? Site, string? Note)>> CallersAsync(ISymbol symbol)
        {
            var targets = new List<(ISymbol Symbol, string? Note)> { (symbol, null) };
            if (symbol.ContainingType is { } type)
            {
                targets.AddRange(type.AllInterfaces
                    .SelectMany(i => i.GetMembers())
                    .Where(m => SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(m)?.OriginalDefinition, symbol.OriginalDefinition))
                    .Select(m => ((ISymbol)m, (string?)$"via {m.ToDisplayString()}")));
            }

            for (var overridden = Overridden(symbol); overridden is not null; overridden = Overridden(overridden))
            {
                targets.Add((overridden, $"via {overridden.ToDisplayString()}"));
            }

            var result = new List<(ISymbol, Location?, string?)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (target, note) in targets)
            {
                foreach (var caller in await SymbolFinder.FindCallersAsync(target, solution, cancellationToken).ConfigureAwait(false))
                {
                    var member = Normalize(ContainingMember(caller.CallingSymbol));
                    var site = caller.Locations.FirstOrDefault(l => l.IsInSource);
                    if (site is not null && seen.Add(Key(member)))
                    {
                        result.Add((member, site, caller.IsDirect ? note : note ?? "via override"));
                    }
                }
            }

            return result;
        }

        private static ISymbol? Overridden(ISymbol symbol) => symbol switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            IEventSymbol @event => @event.OverriddenEvent,
            _ => null,
        };
    }
}
