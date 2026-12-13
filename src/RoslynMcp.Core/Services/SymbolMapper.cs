using Microsoft.CodeAnalysis;
using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

/// <summary>Converts Roslyn symbols and locations into the serialisable models returned to agents.</summary>
public static class SymbolMapper
{
    /// <summary>Fully qualified (no "global::"), member names without parameters: used for name matching.</summary>
    public static readonly SymbolDisplayFormat QualifiedNameFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType,
        genericsOptions: SymbolDisplayGenericsOptions.None);

    public static SymbolSummary ToSummary(ISymbol symbol, Solution solution, SymbolOutput? output = null)
    {
        var compact = output?.Compact == true;
        var includeSource = output is not null && (output.IncludeSource ?? output.Full);
        var sourceLocations = symbol.Locations.Where(l => l.IsInSource).ToArray();
        var project = sourceLocations.Select(l => solution.GetDocument(l.SourceTree)?.Project.Name).FirstOrDefault(n => n is not null);
        return new SymbolSummary(
            symbol.Name,
            GetKind(symbol),
            symbol.ToDisplayString(),
            compact ? null : symbol.ContainingType?.ToDisplayString(),
            !compact && symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null,
            project,
            compact ? null : symbol.GetDocumentationCommentId(),
            sourceLocations.Select(l => ToLocation(l, includeSource)).ToArray(),
            IsFromMetadata: sourceLocations.Length == 0,
            compact ? null : symbol.ContainingAssembly?.Identity.GetDisplayName());
    }

    public static SourceLocation ToLocation(Location location, bool includeLineText = false)
    {
        var span = location.GetMappedLineSpan();
        string? lineText = null;
        if (includeLineText && location.SourceTree is { } tree)
        {
            var sourceText = tree.GetText();
            var line = span.StartLinePosition.Line;
            lineText = line < sourceText.Lines.Count ? sourceText.Lines[line].ToString().Trim() : null;
        }

        return new SourceLocation(
            span.Path,
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1,
            span.EndLinePosition.Line + 1,
            span.EndLinePosition.Character + 1,
            lineText);
    }

    public static string GetKind(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol { IsUnion: true } => "union",
        INamedTypeSymbol { IsRecord: true, TypeKind: TypeKind.Struct } => "record struct",
        INamedTypeSymbol { IsRecord: true } => "record",
        INamedTypeSymbol type => type.TypeKind switch
        {
            TypeKind.Class => "class",
            TypeKind.Interface => "interface",
            TypeKind.Struct => "struct",
            TypeKind.Enum => "enum",
            TypeKind.Delegate => "delegate",
            _ => type.TypeKind.ToString().ToLowerInvariant(),
        },
        IMethodSymbol method => method.MethodKind switch
        {
            MethodKind.Constructor or MethodKind.StaticConstructor => "constructor",
            MethodKind.UserDefinedOperator or MethodKind.Conversion => "operator",
            MethodKind.Destructor => "destructor",
            MethodKind.LocalFunction => "local function",
            _ => "method",
        },
        IPropertySymbol { IsIndexer: true } => "indexer",
        IPropertySymbol => "property",
        IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => "enum member",
        IFieldSymbol { IsConst: true } => "constant",
        IFieldSymbol => "field",
        IEventSymbol => "event",
        INamespaceSymbol => "namespace",
        IParameterSymbol => "parameter",
        ILocalSymbol => "local",
        ITypeParameterSymbol => "type parameter",
        _ => symbol.Kind.ToString().ToLowerInvariant(),
    };
}
