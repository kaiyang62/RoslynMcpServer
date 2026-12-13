using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

/// <inheritdoc cref="ISymbolNavigationService"/>
public sealed partial class SymbolNavigationService(ISolutionProvider solutionProvider, ISymbolResolver resolver) : ISymbolNavigationService
{
    private const int MaxSourceLength = 20_000;

    public async Task<IReadOnlyList<SymbolSummary>> GetDefinitionsAsync(SymbolQuery query, CancellationToken cancellationToken)
    {
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        return symbols.Select(s => SymbolMapper.ToSummary(s, solution)).ToArray();
    }

    public Task<IReadOnlyList<SymbolDetails>> GetSymbolInfoAsync(SymbolQuery query, CancellationToken cancellationToken) =>
        GetSymbolInfoAsync(query, new SymbolOutput(), cancellationToken);

    public async Task<IReadOnlyList<SymbolDetails>> GetSymbolInfoAsync(SymbolQuery query, SymbolOutput output, CancellationToken cancellationToken)
    {
        output.Validate();
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        return await DescribeAsync(solution, symbols, output, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BatchSymbolResult>> BatchQueryAsync(string[] symbols, SymbolOutput output, CancellationToken cancellationToken)
    {
        output.Validate();
        ArgumentNullException.ThrowIfNull(symbols);
        if (symbols.Length is < 1 or > 50)
        {
            throw new ArgumentException("Supply 1 to 50 symbol names.", nameof(symbols));
        }

        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var cache = new Dictionary<string, BatchSymbolResult>(StringComparer.Ordinal);
        var results = new List<BatchSymbolResult>();
        foreach (var name in symbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = name ?? string.Empty;
            if (!cache.TryGetValue(key, out var result))
            {
                try
                {
                    var matches = await resolver.ResolveAsync(solution, new SymbolQuery(key), cancellationToken).ConfigureAwait(false);
                    var details = await DescribeAsync(solution, matches, output, cancellationToken).ConfigureAwait(false);
                    result = new BatchSymbolResult(key, details, matches.Count, matches.Count - output.Offset > output.Limit);
                }
                catch (Exception ex) when (ex is SymbolNotFoundException or ArgumentException)
                {
                    result = new BatchSymbolResult(key, [], 0, false, ex.Message);
                }

                cache.Add(key, result);
            }

            results.Add(result);
        }

        return results;
    }

    private static async Task<List<SymbolDetails>> DescribeAsync(Solution solution, IReadOnlyList<ISymbol> symbols, SymbolOutput output, CancellationToken cancellationToken)
    {
        var results = new List<SymbolDetails>();
        var summaryOptions = output with { IncludeSource = false };
        foreach (var s in symbols.OrderBy(s => s.ToDisplayString(), StringComparer.Ordinal).Skip(output.Offset).Take(output.Limit))
        {
            var summary = SymbolMapper.ToSummary(s, solution, summaryOptions);
            results.Add(new SymbolDetails(
                summary,
                FormatAccessibility(s.DeclaredAccessibility), Modifiers(s),
                (output.IncludeDocumentation ?? !output.Compact) ? Summary(s.GetDocumentationCommentXml(cancellationToken: cancellationToken)) : null,
                TypeOf(s), BaseTypes(s))
            {
                UnionCaseTypes = s is INamedTypeSymbol { IsUnion: true } union ? union.UnionCaseTypes.Select(t => t.ToDisplayString()).ToArray() : null,
                Source = (output.IncludeSource ?? output.Full) && !summary.IsFromMetadata
                    ? (await SourcesAsync(solution, [s], cancellationToken).ConfigureAwait(false)).Select(source => source.Text).ToArray()
                    : null,
            });
        }

        return results;
    }

    public async Task<IReadOnlyList<SymbolSource>> GetSymbolSourceAsync(SymbolQuery query, CancellationToken cancellationToken)
    {
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        var sources = await SourcesAsync(solution, symbols, cancellationToken).ConfigureAwait(false);
        return sources.Count > 0
            ? sources
            : throw new SymbolNotFoundException($"'{query}' is defined in {symbols[0].ContainingAssembly?.Name ?? "metadata"}; no source is available.");
    }

    private static async Task<List<SymbolSource>> SourcesAsync(Solution solution, IReadOnlyList<ISymbol> symbols, CancellationToken cancellationToken)
    {
        var sources = new List<SymbolSource>();
        foreach (var symbol in symbols)
        {
            foreach (var reference in symbol.DeclaringSyntaxReferences)
            {
                var node = await reference.GetSyntaxAsync(cancellationToken).ConfigureAwait(false);
                if (node is VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax field })
                {
                    node = field;
                }

                var span = node.GetLocation().GetLineSpan();
                var text = node.ToString();
                if (text.Length > MaxSourceLength)
                {
                    text = text[..MaxSourceLength] + $"{Environment.NewLine}// ... truncated ({text.Length} characters); use get_document_outline and read the file range instead.";
                }

                sources.Add(new SymbolSource(SymbolMapper.ToSummary(symbol, solution), span.Path, span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1, text));
            }
        }

        return sources;
    }

    public Task<TypeMembers> GetTypeMembersAsync(SymbolQuery query, bool includeInherited, CancellationToken cancellationToken) =>
        GetTypeMembersAsync(query, includeInherited, new SymbolOutput(Limit: int.MaxValue), cancellationToken);

    public async Task<TypeMembers> GetTypeMembersAsync(SymbolQuery query, bool includeInherited, SymbolOutput output, CancellationToken cancellationToken)
    {
        output.Validate();
        var (solution, symbols) = await ResolveAsync(query, cancellationToken).ConfigureAwait(false);
        var type = symbols.Select(s => s as INamedTypeSymbol ?? s.ContainingType).FirstOrDefault(t => t is not null)
            ?? throw new SymbolNotFoundException($"'{query}' is not a type.");

        var members = new List<ISymbol>();
        var overridden = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        for (var current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = includeInherited ? current.BaseType : null)
        {
            var inherited = !SymbolEqualityComparer.Default.Equals(current, type);
            foreach (var member in current.GetMembers().Where(m => IsListable(m, inherited)))
            {
                if (overridden.Contains(member.OriginalDefinition))
                {
                    continue;
                }

                members.Add(member);
                if (Overridden(member) is { } baseMember)
                {
                    overridden.Add(baseMember.OriginalDefinition);
                }
            }
        }

        return new TypeMembers(
            SymbolMapper.ToSummary(type, solution, output),
            members.Skip(output.Offset).Take(output.Limit).Select(m => new MemberInfo(
                m is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ? m.ContainingType.Name : m.Name,
                SymbolMapper.GetKind(m),
                m.ToDisplayString(s_signatureFormat),
                m.ContainingType.ToDisplayString(),
                (output.IncludeDocumentation ?? !output.Compact) ? Summary(m.GetDocumentationCommentXml(cancellationToken: cancellationToken)) : null,
                m.Locations.FirstOrDefault(l => l.IsInSource) is { } location ? SymbolMapper.ToLocation(location, output.IncludeSource ?? output.Full) : null)).ToArray());
    }

    private static readonly SymbolDisplayFormat s_signatureFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeModifiers | SymbolDisplayMemberOptions.IncludeType
            | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeRef | SymbolDisplayMemberOptions.IncludeExplicitInterface,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeParamsRefOut
            | SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeExtensionThis,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        kindOptions: SymbolDisplayKindOptions.IncludeMemberKeyword,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static bool IsListable(ISymbol member, bool inherited) =>
        !member.IsImplicitlyDeclared
        && member is not IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise }
        && (!inherited || member is not IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor })
        && (!inherited || member.DeclaredAccessibility != Accessibility.Private)
        && (member.Locations.Any(l => l.IsInSource) || member.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal);

    private static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        IEventSymbol @event => @event.OverriddenEvent,
        _ => null,
    };

    private async Task<(Solution Solution, IReadOnlyList<ISymbol> Symbols)> ResolveAsync(SymbolQuery query, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        return (solution, await resolver.ResolveAsync(solution, query, cancellationToken).ConfigureAwait(false));
    }

    private static string FormatAccessibility(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Private => "private",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => string.Empty,
    };

    private static string[] Modifiers(ISymbol symbol)
    {
        var modifiers = new List<string>();
        var isStaticClass = symbol is INamedTypeSymbol { IsStatic: true };
        if (symbol.IsStatic)
        {
            modifiers.Add("static");
        }

        if (symbol is INamedTypeSymbol { IsClosed: true })
        {
            modifiers.Add("closed");
        }
        else if (symbol.IsAbstract && !isStaticClass && symbol is not INamedTypeSymbol { TypeKind: TypeKind.Interface } && symbol.ContainingType?.TypeKind != TypeKind.Interface)
        {
            modifiers.Add("abstract");
        }

        if (symbol.IsSealed && !isStaticClass && symbol is not INamedTypeSymbol { TypeKind: TypeKind.Struct or TypeKind.Enum or TypeKind.Delegate })
        {
            modifiers.Add("sealed");
        }

        if (symbol.IsVirtual)
        {
            modifiers.Add("virtual");
        }

        if (symbol.IsOverride)
        {
            modifiers.Add("override");
        }

        if (symbol is IMethodSymbol { IsAsync: true })
        {
            modifiers.Add("async");
        }

        if (symbol is IFieldSymbol { IsReadOnly: true } or INamedTypeSymbol { IsReadOnly: true })
        {
            modifiers.Add("readonly");
        }

        if (symbol is IFieldSymbol { IsConst: true })
        {
            modifiers.Add("const");
        }

        if (symbol.IsExtern)
        {
            modifiers.Add("extern");
        }

        return modifiers.ToArray();
    }

    internal static string? TypeOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.ReturnType.ToDisplayString(),
        IPropertySymbol property => property.Type.ToDisplayString(),
        IFieldSymbol field => field.Type.ToDisplayString(),
        IEventSymbol @event => @event.Type.ToDisplayString(),
        IParameterSymbol parameter => parameter.Type.ToDisplayString(),
        ILocalSymbol local => local.Type.ToDisplayString(),
        _ => null,
    };

    private static string[] BaseTypes(ISymbol symbol)
    {
        if (symbol is not INamedTypeSymbol type)
        {
            return [];
        }

        var bases = new List<string>();
        if (type.BaseType is { SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum or SpecialType.System_MulticastDelegate) } baseType)
        {
            bases.Add(baseType.ToDisplayString());
        }

        bases.AddRange(type.AllInterfaces.Select(i => i.ToDisplayString()));
        return bases.ToArray();
    }

    /// <summary>Extracts the summary text from a documentation comment XML.</summary>
    private static string? Summary(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return null;
        }

        try
        {
            var root = XElement.Parse(xml.TrimStart().StartsWith('<') ? xml : $"<doc>{xml}</doc>");
            var summary = root.DescendantsAndSelf("summary").FirstOrDefault();
            foreach (var cref in (summary ?? root).Descendants().Where(e => e.Attribute("cref") is not null).ToArray())
            {
                cref.ReplaceWith(((string)cref.Attribute("cref")!)[2..]);
            }

            return WhitespaceRegex().Replace((summary ?? root).Value, " ").Trim();
        }
        catch (System.Xml.XmlException)
        {
            return xml.Trim();
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
