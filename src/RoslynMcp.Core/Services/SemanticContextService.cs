using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

public sealed record ScopeSymbol(string Name, string Kind, string Signature, string? Type);
public sealed record ExpressionContext(string? Type, string? ConvertedType, string Nullability, string? Operation, string? Symbol);
public sealed record SemanticContext(string Project, string? Namespace, string? ContainingType, string? Member, bool IsAsync,
    string? ReturnType, string[] Constraints, ExpressionContext? Expression, ScopeSymbol[] Scope, int TotalCount, bool Truncated);

public interface ISemanticContextService
{
    Task<IReadOnlyList<SemanticContext>> GetAsync(string filePath, int line, int column, bool includeExtensions, int limit, int offset, CancellationToken cancellationToken);
}

public sealed class SemanticContextService(ISolutionProvider provider) : ISemanticContextService
{
    private static readonly SymbolDisplayFormat s_format = SymbolDisplayFormat.CSharpErrorMessageFormat
        .WithMiscellaneousOptions(SymbolDisplayFormat.CSharpErrorMessageFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier)
        .WithGenericsOptions(SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints);

    public async Task<IReadOnlyList<SemanticContext>> GetAsync(string filePath, int line, int column, bool includeExtensions, int limit, int offset, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var solution = await provider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var contexts = new List<SemanticContext>();
        foreach (var document in DocumentLocator.GetAll(solution, filePath))
        {
            var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
            if (line < 1 || line > text.Lines.Count || column < 1 || column > text.Lines[line - 1].Span.Length + 1)
            {
                throw new ArgumentException($"Position {line}:{column} is outside '{filePath}'. Lines and columns start at 1.");
            }

            var position = text.Lines[line - 1].Start + column - 1;
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var token = root!.FindToken(position);
            var expression = token.Parent?.FirstAncestorOrSelf<ExpressionSyntax>(e => e.Span.Contains(position));
            // A method name alone is a method group. Report the invocation's actual result type.
            if (expression is SimpleNameSyntax name && name.Parent is MemberAccessExpressionSyntax access && access.Name == name)
            {
                expression = access;
            }

            if (expression?.Parent is InvocationExpressionSyntax call && call.Expression == expression)
            {
                expression = call;
            }

            var enclosing = model!.GetEnclosingSymbol(position, cancellationToken);
            var type = enclosing as INamedTypeSymbol ?? enclosing?.ContainingType;
            var method = enclosing as IMethodSymbol;
            var visible = model.LookupSymbols(position)
                .Where(s => s is ILocalSymbol or IParameterSymbol or IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction })
                .Where(s => s is not ILocalSymbol || s.Locations.All(l => l.SourceSpan.Start <= position))
                .Where(s => method?.IsStatic != true || s.IsStatic || s is ILocalSymbol or IParameterSymbol or IMethodSymbol { MethodKind: MethodKind.LocalFunction });
            ExpressionContext? details = null;
            if (expression is not null)
            {
                var info = model.GetTypeInfo(expression, cancellationToken);
                details = new ExpressionContext(info.Type?.ToDisplayString(), info.ConvertedType?.ToDisplayString(), info.Nullability.FlowState.ToString(),
                    model.GetOperation(expression, cancellationToken)?.Kind.ToString(), model.GetSymbolInfo(expression, cancellationToken).Symbol?.ToDisplayString());
                if (includeExtensions && info.Type is { } receiver)
                {
                    visible = visible.Concat(model.LookupSymbols(position, receiver, includeReducedExtensionMethods: true)
                        .OfType<IMethodSymbol>().Where(m => m.ReducedFrom is not null));
                }
            }

            var items = visible.OrderBy(s => s is ILocalSymbol or IParameterSymbol ? 0 : s is IMethodSymbol ? 2 : 1)
                .ThenBy(s => s.Name, StringComparer.Ordinal).ThenBy(s => s.ToDisplayString(), StringComparer.Ordinal).ToArray();
            var constraints = token.Parent?.AncestorsAndSelf().SelectMany(n => n.ChildNodes().OfType<TypeParameterConstraintClauseSyntax>())
                .Select(c => c.ToString()).ToArray() ?? [];
            contexts.Add(new SemanticContext(document.Project.Name, enclosing?.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null,
                type?.ToDisplayString(), enclosing?.ToDisplayString(), method?.IsAsync == true, method?.ReturnType.ToDisplayString(), constraints, details,
                items.Skip(offset).Take(limit).Select(s => new ScopeSymbol(s.Name, SymbolMapper.GetKind(s), s.ToDisplayString(s_format),
                    SymbolNavigationService.TypeOf(s))).ToArray(), items.Length, items.Length - offset > limit));
        }

        return contexts;
    }
}
