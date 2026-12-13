using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

public sealed record ImpactRequest(int Depth = 3, int MaxNodes = 150, int Limit = 50, int Offset = 0, bool IncludeSource = false);
public sealed record ImpactSite(string Member, string Project, int Depth, string Kind, SourceLocation Site, string[] Path);
public sealed record RelatedTest(string Name, string Framework, string Project, SourceLocation Location, string[] Path, string Filter);
public sealed record TestMatches(string Symbol, RelatedTest[] Tests, int TotalCount, bool Truncated, bool NodeLimitReached);
public sealed record ChangeImpact(string Symbol, string ChangeKind, string RiskLevel, string[] AffectedProjects, string[] AffectedFiles,
    int DirectCallers, int IndirectCallers, string[] InterfaceContracts, string[] Implementations, int RelatedTests,
    ImpactSite[] Sites, int TotalCount, bool Truncated, bool NodeLimitReached);

public interface IImpactService
{
    Task<IReadOnlyList<ChangeImpact>> AnalyzeAsync(SymbolQuery query, string changeKind, ImpactRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<TestMatches>> FindTestsAsync(SymbolQuery query, ImpactRequest request, CancellationToken cancellationToken);
}

/// <summary>Walk inbound source references breadth first. One shortest path per member prevents recursion and double counting.</summary>
public sealed class ImpactService(ISolutionProvider provider, ISymbolResolver resolver) : IImpactService
{
    private static readonly string[] s_changes = ["general", "delete", "rename", "signature", "parameters", "returnType", "accessibility", "async", "baseType"];

    public async Task<IReadOnlyList<ChangeImpact>> AnalyzeAsync(SymbolQuery query, string changeKind, ImpactRequest request, CancellationToken cancellationToken)
    {
        var kind = s_changes.FirstOrDefault(k => k.Equals(changeKind, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Use one of {string.Join(", ", s_changes)}.", nameof(changeKind));
        var solution = await provider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var results = new List<ChangeImpact>();
        foreach (var symbol in await resolver.ResolveAsync(solution, query, cancellationToken).ConfigureAwait(false))
        {
            var walk = await WalkAsync(solution, symbol, request, cancellationToken).ConfigureAwait(false);
            var implementations = await ReferenceService.FindImplementationsAsync(solution, [symbol], cancellationToken).ConfigureAwait(false);
            foreach (var definition in implementations.Append(SymbolMapper.ToSummary(symbol, solution)))
            {
                if (definition.Project is { } project)
                {
                    walk.Projects.Add(project);
                }

                walk.Files.UnionWith(definition.Locations.Select(l => l.FilePath));
            }

            var sites = walk.Sites;
            var contract = walk.Contracts.Count > 0 || implementations.Length > 0;
            var high = walk.Truncated || walk.Projects.Count > 1 || (kind != "general" && contract) || (kind == "delete" && sites.Count > 0);
            var risk = high ? "high" : contract || sites.Count > 0 ? "medium" : "low";
            results.Add(new ChangeImpact(symbol.ToDisplayString(), kind, risk, walk.Projects.Order(StringComparer.Ordinal).ToArray(),
                walk.Files.Order(StringComparer.Ordinal).ToArray(), sites.Count(s => s.Depth == 1), sites.Count(s => s.Depth > 1),
                walk.Contracts.Order(StringComparer.Ordinal).ToArray(), implementations.Select(i => i.DisplayName).ToArray(), walk.Tests.Count,
                sites.Skip(request.Offset).Take(request.Limit).ToArray(), sites.Count, walk.Truncated || sites.Count - request.Offset > request.Limit, walk.Truncated));
        }

        return results;
    }

    public async Task<IReadOnlyList<TestMatches>> FindTestsAsync(SymbolQuery query, ImpactRequest request, CancellationToken cancellationToken)
    {
        var solution = await provider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var results = new List<TestMatches>();
        foreach (var symbol in await resolver.ResolveAsync(solution, query, cancellationToken).ConfigureAwait(false))
        {
            var walk = await WalkAsync(solution, symbol, request, cancellationToken).ConfigureAwait(false);
            results.Add(new TestMatches(symbol.ToDisplayString(), walk.Tests.Skip(request.Offset).Take(request.Limit).ToArray(),
                walk.Tests.Count, walk.Truncated || walk.Tests.Count - request.Offset > request.Limit, walk.Truncated));
        }

        return results;
    }

    private static async Task<Traversal> WalkAsync(Solution solution, ISymbol root, ImpactRequest request, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.Limit);
        if (request.Depth is < 1 or > 10 || request.MaxNodes is < 1 or > 1000)
        {
            throw new ArgumentException("Use depth 1–10 and maxNodes 1–1000.", nameof(request));
        }

        var walk = new Traversal();
        var queue = new Queue<(ISymbol Member, string[] Path)>();
        queue.Enqueue((root, [root.ToDisplayString()]));
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { root };
        while (queue.TryDequeue(out var entry))
        {
            var references = await SymbolFinder.FindReferencesAsync(entry.Member, solution, cancellationToken).ConfigureAwait(false);
            foreach (var group in references.OrderBy(g => g.Definition.ToDisplayString(), StringComparer.Ordinal))
            {
                if (entry.Path.Length == 1 && (group.Definition.ContainingType?.TypeKind == TypeKind.Interface || group.Definition is INamedTypeSymbol { TypeKind: TypeKind.Interface }))
                {
                    walk.Contracts.Add(group.Definition.ToDisplayString());
                    var contract = SymbolMapper.ToSummary(group.Definition, solution);
                    if (contract.Project is { } project)
                    {
                        walk.Projects.Add(project);
                    }

                    walk.Files.UnionWith(contract.Locations.Select(l => l.FilePath));
                }

                SemanticModel? model = null;
                DocumentId? lastDocument = null;
                foreach (var reference in group.Locations.Where(l => l.Location.IsInSource)
                    .OrderBy(l => l.Document.FilePath, StringComparer.Ordinal).ThenBy(l => l.Location.SourceSpan.Start))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var location = reference.Location;
                    var kind = ReferenceClassifier.Classify(location, group.Definition);
                    if (kind is ReferenceClassifier.Documentation or ReferenceClassifier.Using)
                    {
                        continue;
                    }

                    var document = reference.Document;
                    walk.Projects.Add(document.Project.Name);
                    walk.Files.Add(location.SourceTree!.FilePath);
                    if (document.Id != lastDocument)
                    {
                        model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                        lastDocument = document.Id;
                    }

                    var enclosing = model!.GetEnclosingSymbol(location.SourceSpan.Start, cancellationToken);
                    if (enclosing is null or INamespaceSymbol)
                    {
                        continue;
                    }

                    var member = CallGraphService.Normalize(ReferenceService.ContainingMember(enclosing));
                    if (!seen.Add(member))
                    {
                        continue;
                    }

                    if (walk.Sites.Count >= request.MaxNodes)
                    {
                        walk.Truncated = true;
                        return walk;
                    }

                    string[] path = [.. entry.Path, member.ToDisplayString()];
                    walk.Sites.Add(new ImpactSite(member.ToDisplayString(), document.Project.Name, entry.Path.Length, kind,
                        SymbolMapper.ToLocation(location, request.IncludeSource), path));
                    if (member is IMethodSymbol method && TestFramework(method) is { } framework && method.Locations.FirstOrDefault(l => l.IsInSource) is { } declaration)
                    {
                        var name = method.ContainingType.ToDisplayString() + "." + method.Name;
                        walk.Tests.Add(new RelatedTest(name, framework, document.Project.Name, SymbolMapper.ToLocation(declaration), path, $"FullyQualifiedName={name}"));
                    }

                    if (entry.Path.Length < request.Depth && member is IMethodSymbol or IFieldSymbol or IPropertySymbol or IEventSymbol)
                    {
                        queue.Enqueue((member, path));
                    }
                }
            }
        }

        return walk;
    }

    private static string? TestFramework(IMethodSymbol method)
    {
        foreach (var attribute in method.GetAttributes())
        {
            for (var type = attribute.AttributeClass; type is not null; type = type.BaseType)
            {
                switch (type.ToDisplayString())
                {
                    case "Xunit.FactAttribute" or "Xunit.TheoryAttribute":
                        return "xUnit";
                    case "NUnit.Framework.TestAttribute" or "NUnit.Framework.TestCaseAttribute" or "NUnit.Framework.TestCaseSourceAttribute" or "NUnit.Framework.TheoryAttribute":
                        return "NUnit";
                    case "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute" or "Microsoft.VisualStudio.TestTools.UnitTesting.DataTestMethodAttribute":
                        return "MSTest";
                }
            }
        }

        return null;
    }

    private sealed class Traversal
    {
        public List<ImpactSite> Sites { get; } = [];
        public List<RelatedTest> Tests { get; } = [];
        public HashSet<string> Files { get; } = new(PathUtilities.Comparer);
        public HashSet<string> Projects { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Contracts { get; } = new(StringComparer.Ordinal);
        public bool Truncated { get; set; }
    }
}
