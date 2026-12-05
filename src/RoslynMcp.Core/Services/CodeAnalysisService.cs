using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

public interface ICodeAnalysisService
{
    /// <summary>Declarations with no references anywhere in the solution (non-public only, unless asked).</summary>
    Task<IReadOnlyList<SymbolSummary>> FindUnusedSymbolsAsync(string? projectName, bool includePublic, int limit, CancellationToken cancellationToken);

    /// <summary>Cyclomatic complexity, nesting depth and length per member, most complex first.</summary>
    Task<IReadOnlyList<MemberComplexity>> GetComplexityMetricsAsync(string? filePath, string? projectName, int minimumComplexity, CancellationToken cancellationToken);

    /// <summary>Lists source-generator output; with <paramref name="hintName"/>, also returns its text.</summary>
    Task<GeneratedDocuments> GetGeneratedDocumentsAsync(string? projectName, string? hintName, CancellationToken cancellationToken);
}

/// <inheritdoc cref="ICodeAnalysisService"/>
public sealed class CodeAnalysisService(ISolutionProvider solutionProvider) : ICodeAnalysisService
{
    public async Task<IReadOnlyList<SymbolSummary>> FindUnusedSymbolsAsync(string? projectName, bool includePublic, int limit, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var unused = new List<ISymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in Projects(solution, projectName))
        {
            var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
            foreach (var symbol in SourceSymbols(compilation!.Assembly.GlobalNamespace).Where(s => IsCandidate(s, includePublic, compilation)))
            {
                if (unused.Count >= limit || !seen.Add(symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString()))
                {
                    continue;
                }

                var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken).ConfigureAwait(false);
                if (!references.SelectMany(r => r.Locations).Any(l => !l.IsImplicit))
                {
                    unused.Add(symbol);
                }
            }
        }

        return unused.Select(s => SymbolMapper.ToSummary(s, solution)).OrderBy(s => s.DisplayName, StringComparer.Ordinal).ToArray();
    }

    public async Task<IReadOnlyList<MemberComplexity>> GetComplexityMetricsAsync(string? filePath, string? projectName, int minimumComplexity, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var documents = filePath is { Length: > 0 }
            ? [DocumentLocator.Get(solution, filePath)]
            : Projects(solution, projectName).SelectMany(p => p.Documents).Where(d => d.FilePath is not null && d.SourceCodeKind == SourceCodeKind.Regular)
                .DistinctBy(d => d.FilePath, PathUtilities.Comparer).ToArray();

        var results = new List<MemberComplexity>();
        foreach (var document in documents)
        {
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            foreach (var member in root!.DescendantNodes().Where(n => n is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or PropertyDeclarationSyntax { ExpressionBody: not null }))
            {
                var body = member switch
                {
                    BaseMethodDeclarationSyntax m => (SyntaxNode?)m.Body ?? m.ExpressionBody,
                    AccessorDeclarationSyntax a => (SyntaxNode?)a.Body ?? a.ExpressionBody,
                    PropertyDeclarationSyntax p => p.ExpressionBody,
                    _ => null,
                };
                if (body is null)
                {
                    continue;
                }

                var symbol = model!.GetDeclaredSymbol(member, cancellationToken);
                var span = member.GetLocation().GetLineSpan();
                var complexity = 1 + body.DescendantNodesAndSelf().Count(IsDecisionPoint);
                if (complexity >= minimumComplexity)
                {
                    results.Add(new MemberComplexity(
                        symbol?.ToDisplayString() ?? member.ToString()[..Math.Min(60, member.ToString().Length)],
                        symbol is null ? "member" : SymbolMapper.GetKind(symbol),
                        document.FilePath!,
                        span.StartLinePosition.Line + 1,
                        complexity,
                        MaxNesting(body, 0),
                        span.EndLinePosition.Line - span.StartLinePosition.Line + 1));
                }
            }
        }

        return results.OrderByDescending(r => r.CyclomaticComplexity).ThenByDescending(r => r.MaxNesting).ThenBy(r => r.Member, StringComparer.Ordinal).ToArray();
    }

    public async Task<GeneratedDocuments> GetGeneratedDocumentsAsync(string? projectName, string? hintName, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var documents = new List<GeneratedDocumentInfo>();
        foreach (var project in Projects(solution, projectName))
        {
            var candidates = new List<(Document Document, string HintName, string? Generator, string Kind)>();
            candidates.AddRange(project.Documents.Where(d => d.FilePath?.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) == true && Path.GetFileName(Path.GetDirectoryName(d.FilePath)) == "obj")
                .Select(d => (d, d.Name, (string?)null, "implicit usings")));
            foreach (var generated in await project.GetSourceGeneratedDocumentsAsync(cancellationToken).ConfigureAwait(false))
            {
                candidates.Add((generated, generated.HintName, Path.GetFileName(Path.GetDirectoryName(generated.FilePath)), "source generator"));
            }

            foreach (var (document, name, generator, kind) in candidates)
            {
                var wanted = hintName is null || string.Equals(name, hintName, StringComparison.OrdinalIgnoreCase);
                if (!wanted)
                {
                    continue;
                }

                var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                documents.Add(new GeneratedDocumentInfo(project.Name, name, generator, kind, document.FilePath ?? name, text.Lines.Count, hintName is null ? null : text.ToString()));
            }
        }

        return documents.Count == 0 && hintName is not null
            ? throw new DocumentNotFoundException($"No generated document named '{hintName}'. Call get_generated_code without hintName to list them.")
            : new GeneratedDocuments(documents);
    }

    private static Project[] Projects(Solution solution, string? projectName) =>
        projectName is { Length: > 0 } ? DocumentService.FindProjects(solution, projectName) : solution.Projects.ToArray();

    private static IEnumerable<ISymbol> SourceSymbols(INamespaceOrTypeSymbol container)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamespaceOrTypeSymbol nested)
            {
                if (nested is INamedTypeSymbol type && type.Locations.Any(l => l.IsInSource))
                {
                    yield return type;
                }

                foreach (var child in SourceSymbols(nested))
                {
                    yield return child;
                }
            }
            else if (member.Locations.Any(l => l.IsInSource))
            {
                yield return member;
            }
        }
    }

    /// <summary>Skips anything that can be used without a visible reference: overrides, interface members, entry points, attributed or public API.</summary>
    private static bool IsCandidate(ISymbol symbol, bool includePublic, Compilation compilation)
    {
        if (symbol.IsImplicitlyDeclared || symbol.IsOverride || symbol.GetAttributes().Length > 0 || symbol is INamespaceSymbol)
        {
            return false;
        }

        if (!includePublic && IsExternallyVisible(symbol))
        {
            return false;
        }

        if (symbol is IMethodSymbol method)
        {
            if (method.MethodKind != MethodKind.Ordinary || SymbolEqualityComparer.Default.Equals(method, compilation.GetEntryPoint(CancellationToken.None))
                || method.Name is "Main" or "<Main>$")
            {
                return false;
            }
        }

        if (symbol is IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } || symbol is IMethodSymbol { MethodKind: MethodKind.Constructor })
        {
            return false;
        }

        return symbol.ContainingType is null || !symbol.ContainingType.AllInterfaces
            .SelectMany(i => i.GetMembers())
            .Any(m => SymbolEqualityComparer.Default.Equals(symbol.ContainingType.FindImplementationForInterfaceMember(m), symbol));
    }

    private static bool IsExternallyVisible(ISymbol symbol)
    {
        for (var current = symbol; current is not null and not INamespaceSymbol; current = current.ContainingSymbol)
        {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDecisionPoint(SyntaxNode node) => node.Kind() switch
    {
        SyntaxKind.IfStatement or SyntaxKind.ConditionalExpression or SyntaxKind.CaseSwitchLabel or SyntaxKind.CasePatternSwitchLabel
            or SyntaxKind.ForStatement or SyntaxKind.ForEachStatement or SyntaxKind.ForEachVariableStatement or SyntaxKind.WhileStatement
            or SyntaxKind.DoStatement or SyntaxKind.CatchClause or SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression
            or SyntaxKind.CoalesceExpression => true,
        SyntaxKind.SwitchExpressionArm => ((SwitchExpressionArmSyntax)node).Pattern is not DiscardPatternSyntax,
        _ => false,
    };

    private static int MaxNesting(SyntaxNode node, int depth)
    {
        var max = depth;
        foreach (var child in node.ChildNodes())
        {
            var nests = child is IfStatementSyntax { Parent: not ElseClauseSyntax } or ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax
                or DoStatementSyntax or SwitchStatementSyntax or TryStatementSyntax or UsingStatementSyntax or LockStatementSyntax;
            max = Math.Max(max, MaxNesting(child, nests ? depth + 1 : depth));
        }

        return max;
    }
}
