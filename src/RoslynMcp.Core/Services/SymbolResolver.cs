using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.FindSymbols;

namespace RoslynMcp.Core.Services;

/// <inheritdoc cref="ISymbolResolver"/>
public sealed partial class SymbolResolver : ISymbolResolver
{
    private const int MaxSymbols = 25;
    private const int MaxSuggestions = 5;

    public Task<IReadOnlyList<ISymbol>> ResolveAsync(Solution solution, SymbolQuery query, CancellationToken cancellationToken)
    {
        if (query.HasPosition)
        {
            return ResolveAtPositionAsync(solution, query, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(query.SymbolName))
        {
            return ResolveByNameAsync(solution, query.SymbolName.Trim(), cancellationToken);
        }

        throw new ArgumentException("Provide symbolName, or filePath and line (optionally column).", nameof(query));
    }

    private static async Task<IReadOnlyList<ISymbol>> ResolveAtPositionAsync(Solution solution, SymbolQuery query, CancellationToken cancellationToken)
    {
        var documents = DocumentLocator.FindAll(solution, query.FilePath!);
        if (documents.Count == 0)
        {
            throw new SymbolNotFoundException($"'{query.FilePath}' is not part of the loaded solution.");
        }

        // A file of a multi-targeted project exists once per framework; code under #if may only bind in one of them.
        SymbolNotFoundException? lastError = null;
        foreach (var document in documents)
        {
            try
            {
                return await ResolveAtPositionAsync(document, query, cancellationToken).ConfigureAwait(false);
            }
            catch (SymbolNotFoundException ex)
            {
                lastError = ex;
            }
        }

        throw lastError!;
    }

    private static async Task<IReadOnlyList<ISymbol>> ResolveAtPositionAsync(Document document, SymbolQuery query, CancellationToken cancellationToken)
    {
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var lineNumber = query.Line!.Value;
        if (lineNumber < 1 || lineNumber > text.Lines.Count)
        {
            throw new SymbolNotFoundException($"Line {lineNumber} is outside {Path.GetFileName(document.FilePath)} ({text.Lines.Count} lines).");
        }

        var line = text.Lines[lineNumber - 1];
        if (query.Column is { } column)
        {
            var position = Math.Min(line.Start + Math.Max(column - 1, 0), line.End);
            var symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position, cancellationToken).ConfigureAwait(false);
            if (symbol is null && position > line.Start)
            {
                symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position - 1, cancellationToken).ConfigureAwait(false);
            }

            return symbol is null
                ? throw new SymbolNotFoundException($"No symbol at {query}. Line text: {line.ToString().Trim()}")
                : [Normalize(symbol)];
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        var simpleName = query.SymbolName is null ? null : SimpleName(StripParameters(query.SymbolName).Name);
        ISymbol? referenced = null;
        foreach (var token in root!.DescendantTokens(line.Span).Where(t => t.IsKind(SyntaxKind.IdentifierToken) && line.Span.Contains(t.SpanStart)))
        {
            if (simpleName is not null && token.ValueText != simpleName)
            {
                continue;
            }

            var declared = model!.GetDeclaredSymbol(token.Parent!, cancellationToken);
            if (declared is not null && declared.Locations.Any(l => l.SourceSpan == token.Span))
            {
                return [declared];
            }

            referenced ??= await SymbolFinder.FindSymbolAtPositionAsync(document, token.SpanStart, cancellationToken).ConfigureAwait(false);
        }

        if (referenced is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor && constructor.ContainingType.Name == simpleName)
        {
            // "Circle" on a line with "new Circle(...)" means the type, not its constructor.
            referenced = constructor.ContainingType;
        }

        return referenced is null
            ? throw new SymbolNotFoundException($"No symbol{(simpleName is null ? string.Empty : $" named '{simpleName}'")} on line {lineNumber}: {line.ToString().Trim()}")
            : [Normalize(referenced)];
    }

    private static async Task<IReadOnlyList<ISymbol>> ResolveByNameAsync(Solution solution, string name, CancellationToken cancellationToken)
    {
        IEnumerable<ISymbol> found = DocumentationIdRegex().IsMatch(name)
            ? await ResolveDocumentationIdAsync(solution, name, cancellationToken).ConfigureAwait(false)
            : await ResolveQualifiedNameAsync(solution, name, cancellationToken).ConfigureAwait(false);

        var distinct = found
            .Select(Normalize)
            .GroupBy(s => s.GetDocumentationCommentId() ?? s.ToDisplayString(), StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(s => s.Locations.Any(l => l.IsInSource)).First())
            .Take(MaxSymbols)
            .ToArray();
        if (distinct.Length > 0)
        {
            return distinct;
        }

        var suggestions = await SuggestAsync(solution, name, cancellationToken).ConfigureAwait(false);
        throw new SymbolNotFoundException(suggestions.Count == 0
            ? $"No symbol named '{name}' was found. Try search_symbols with part of the name."
            : $"No symbol named '{name}' was found. Did you mean: {string.Join(", ", suggestions)}?");
    }

    private static async Task<List<ISymbol>> ResolveDocumentationIdAsync(Solution solution, string id, CancellationToken cancellationToken)
    {
        var symbols = new List<ISymbol>();
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
            if (compilation is not null)
            {
                symbols.AddRange(DocumentationCommentId.GetSymbolsForDeclarationId(id, compilation));
            }
        }

        return symbols;
    }

    private static async Task<List<ISymbol>> ResolveQualifiedNameAsync(Solution solution, string name, CancellationToken cancellationToken)
    {
        var (qualified, parameters) = StripParameters(name);
        var simple = SimpleName(qualified);
        if (ConstructorOwner(qualified) is { } owner)
        {
            var types = await ResolveQualifiedNameAsync(solution, owner, cancellationToken).ConfigureAwait(false);
            var constructors = types.OfType<INamedTypeSymbol>()
                .SelectMany(t => t.InstanceConstructors)
                .Where(c => c.Locations.Any(l => l.IsInSource) && MatchesParameters(c, parameters))
                .ToList<ISymbol>();
            if (constructors.Count > 0)
            {
                return constructors;
            }
        }

        foreach (var ignoreCase in new[] { false, true })
        {
            var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var declarations = await SymbolFinder.FindSourceDeclarationsAsync(solution, simple, ignoreCase, SymbolFilter.All, cancellationToken).ConfigureAwait(false);
            var matches = declarations.Where(s => MatchesQualifiedName(s, qualified, comparison) && MatchesParameters(s, parameters)).ToList();
            if (matches.Count > 0)
            {
                return matches;
            }
        }

        return await ResolveMetadataAsync(solution, qualified, parameters, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Resolves framework or package symbols such as "System.String" or "System.Console.WriteLine".</summary>
    private static async Task<List<ISymbol>> ResolveMetadataAsync(Solution solution, string qualified, string? parameters, CancellationToken cancellationToken)
    {
        if (!qualified.Contains('.', StringComparison.Ordinal))
        {
            return [];
        }

        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
            if (compilation?.GetTypeByMetadataName(qualified) is { } type)
            {
                return [type];
            }

            var lastDot = qualified.LastIndexOf('.');
            if (compilation?.GetTypeByMetadataName(qualified[..lastDot]) is { } container)
            {
                var members = container.GetMembers(qualified[(lastDot + 1)..]).Where(m => MatchesParameters(m, parameters)).ToList();
                if (members.Count > 0)
                {
                    return members;
                }
            }
        }

        return [];
    }

    private static async Task<List<string>> SuggestAsync(Solution solution, string name, CancellationToken cancellationToken)
    {
        var simple = SimpleName(StripParameters(name).Name);
        if (simple.Length == 0)
        {
            return [];
        }

        var similar = (await SymbolFinder.FindSourceDeclarationsWithPatternAsync(solution, simple, SymbolFilter.TypeAndMember, cancellationToken).ConfigureAwait(false)).ToList();
        if (similar.Count == 0)
        {
            // Not a substring or camel-case match: fall back to typo tolerance ("Calculatr" -> "Calculator").
            var close = await SymbolFinder.FindSourceDeclarationsAsync(solution, n => EditDistance.IsClose(n, simple), SymbolFilter.TypeAndMember, cancellationToken).ConfigureAwait(false);
            similar = close.OrderBy(s => EditDistance.Compute(s.Name, simple)).ToList();
        }

        return similar.Select(s => s.ToDisplayString()).Distinct(StringComparer.Ordinal).Take(MaxSuggestions).ToList();
    }

    private static bool MatchesQualifiedName(ISymbol symbol, string requested, StringComparison comparison)
    {
        var full = symbol.ToDisplayString(SymbolMapper.QualifiedNameFormat);
        return full.Equals(requested, comparison) || full.EndsWith("." + requested, comparison);
    }

    private static bool MatchesParameters(ISymbol symbol, string? requested)
    {
        if (requested is null)
        {
            return true;
        }

        var parameters = symbol switch
        {
            IMethodSymbol method => method.Parameters,
            IPropertySymbol property => property.Parameters,
            _ => default,
        };
        if (parameters.IsDefault)
        {
            return false;
        }

        var wanted = requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return wanted.Length == parameters.Length && wanted.Zip(parameters).All(pair =>
            pair.First.Equals(pair.Second.Type.ToDisplayString(), StringComparison.OrdinalIgnoreCase)
            || pair.First.Equals(pair.Second.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), StringComparison.OrdinalIgnoreCase)
            || pair.First.Equals(pair.Second.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Splits "A.B.M(int, string)" into ("A.B.M", "int, string") and drops generic arguments.</summary>
    private static (string Name, string? Parameters) StripParameters(string name)
    {
        var open = name.IndexOf('(', StringComparison.Ordinal);
        var qualified = open < 0 ? name : name[..open];
        var parameters = open < 0 ? null : name[(open + 1)..].TrimEnd(')', ' ');
        while (GenericArgumentsRegex().IsMatch(qualified))
        {
            qualified = GenericArgumentsRegex().Replace(qualified, string.Empty);
        }

        return (qualified.Trim(), parameters);
    }

    /// <summary>"Shop.Order.Order", "Order.ctor" or "Order.#ctor" name a constructor of Order: returns "Shop.Order" / "Order".</summary>
    private static string? ConstructorOwner(string qualified)
    {
        var segments = qualified.Split('.');
        return segments.Length >= 2 && (segments[^1] == segments[^2] || segments[^1] is "ctor" or "#ctor" or "")
            ? string.Join('.', segments[..^1]).TrimEnd('.')
            : null;
    }

    private static string SimpleName(string qualified) => qualified[(qualified.LastIndexOf('.') + 1)..];

    /// <summary>Navigates from constructed generics, reduced extensions and aliases to the declared symbol.</summary>
    private static ISymbol Normalize(ISymbol symbol) => symbol switch
    {
        IAliasSymbol alias => alias.Target,
        IMethodSymbol { ReducedFrom: { } reduced } => reduced,
        _ => symbol.OriginalDefinition,
    };

    [GeneratedRegex("^[NTFPME]:")]
    private static partial Regex DocumentationIdRegex();

    [GeneratedRegex("<[^<>]*>")]
    private static partial Regex GenericArgumentsRegex();
}
