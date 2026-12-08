using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Editing;

/// <param name="InterfaceName">Defaults to "I" + the type name.</param>
/// <param name="Members">Member names to include; defaults to every public instance method, property, indexer and event.</param>
/// <param name="SameFile">Declare the interface above the type instead of in a new file named after it.</param>
public sealed record ExtractInterfaceRequest(string? InterfaceName = null, IReadOnlyList<string>? Members = null, bool SameFile = false);

public interface IExtractInterfaceService
{
    Task<EditResult> ExtractInterfaceAsync(SymbolQuery type, ExtractInterfaceRequest request, EditOptions options, CancellationToken cancellationToken);
}

/// <summary>
/// Creates an interface from a class's or struct's public members (with their XML docs), adds it to the type's base
/// list, and writes it to a new file next to the type (registered in legacy projects' Compile items).
/// </summary>
public sealed class ExtractInterfaceService(ISolutionProvider solutionProvider, ISymbolResolver resolver, ISolutionChangeApplier applier, IFileSystem fileSystem) : IExtractInterfaceService
{
    public async Task<EditResult> ExtractInterfaceAsync(SymbolQuery type, ExtractInterfaceRequest request, EditOptions options, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var symbols = await resolver.ResolveAsync(solution, type, cancellationToken).ConfigureAwait(false);
        var target = symbols.Select(s => s as INamedTypeSymbol ?? s.ContainingType).FirstOrDefault(t => t is { TypeKind: TypeKind.Class or TypeKind.Struct })
            ?? throw new EditRejectedException($"'{type}' is not a class or struct.");
        var declaration = target.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax(cancellationToken))
            .OfType<TypeDeclarationSyntax>()
            .FirstOrDefault()
            ?? throw new EditRejectedException($"{target.ToDisplayString()} has no source declaration.");

        var name = request.InterfaceName is { Length: > 0 } given ? given : "I" + target.Name;
        if (!SyntaxFacts.IsValidIdentifier(name))
        {
            throw new EditRejectedException($"'{name}' is not a valid C# identifier.");
        }

        if (target.AllInterfaces.Any(i => i.Name == name) || target.ContainingNamespace.GetTypeMembers(name).Length > 0)
        {
            throw new EditRejectedException($"A type named {name} already exists in {target.ContainingNamespace.ToDisplayString()}.");
        }

        var members = SelectMembers(target, request.Members);
        var document = solution.GetDocument(declaration.SyntaxTree)!;
        var root = (CompilationUnitSyntax)await declaration.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        var typeParameters = declaration.TypeParameterList?.ToString() ?? string.Empty;
        var interfaceText = BuildInterface(name, declaration, members, cancellationToken);
        var newline = DetectNewLine(root);

        // The type now implements the interface.
        var baseType = SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName(name + typeParameters));
        var updatedDeclaration = AddBaseType(declaration, baseType);
        var changed = solution;
        var filePath = document.FilePath!;
        string summary;

        if (request.SameFile)
        {
            var indentation = declaration.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
            // The interface takes the type's place (and its blank line); the type follows after a blank line.
            var leading = declaration.GetLeadingTrivia();
            var interfaceNode = (SyntaxFactory.ParseMemberDeclaration(Indent(interfaceText, indentation, newline))
                ?? throw new EditRejectedException("Could not generate the interface declaration."))
                .WithLeadingTrivia(leading.Where(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))
                .WithTrailingTrivia(SyntaxFactory.EndOfLine(newline));
            var spaced = leading.Count > 0 && leading[0].IsKind(SyntaxKind.EndOfLineTrivia)
                ? updatedDeclaration
                : updatedDeclaration.WithLeadingTrivia(leading.Insert(0, SyntaxFactory.EndOfLine(newline)));
            var newRoot = root.ReplaceNode(declaration, [interfaceNode, spaced]);
            foreach (var id in solution.GetDocumentIdsWithFilePath(filePath))
            {
                changed = changed.WithDocumentSyntaxRoot(id, newRoot);
            }

            summary = $"Extracted interface {name} ({members.Count} members) from {target.Name} in {Path.GetFileName(filePath)}";
        }
        else
        {
            var newPath = Path.Combine(Path.GetDirectoryName(filePath)!, name + ".cs");
            if (solution.GetDocumentIdsWithFilePath(newPath).Length > 0 || fileSystem.FileExists(newPath))
            {
                throw new EditRejectedException($"{newPath} already exists; pass sameFile=true or another interfaceName.");
            }

            var newRoot = root.ReplaceNode(declaration, updatedDeclaration);
            var fileText = BuildFile(root, declaration, interfaceText, newline);
            foreach (var id in solution.GetDocumentIdsWithFilePath(filePath))
            {
                var original = solution.GetDocument(id)!;
                changed = changed.WithDocumentSyntaxRoot(id, newRoot)
                    .AddDocument(DocumentId.CreateNewId(id.ProjectId, newPath), name + ".cs", fileText, original.Folders, newPath);
            }

            summary = $"Extracted interface {name} ({members.Count} members) from {target.Name} into {Path.GetFileName(newPath)}";
        }

        return await applier.ApplyAsync(solution, changed, summary, options, null, cancellationToken).ConfigureAwait(false);
    }

    private static List<ISymbol> SelectMembers(INamedTypeSymbol type, IReadOnlyList<string>? names)
    {
        var candidates = type.GetMembers()
            .Where(m => m.DeclaredAccessibility == Accessibility.Public && !m.IsStatic && !m.IsImplicitlyDeclared && !m.IsOverride
                && m.Locations.Any(l => l.IsInSource)
                && m is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IEventSymbol)
            .ToList();
        if (names is not { Count: > 0 })
        {
            return candidates.Count > 0
                ? candidates
                : throw new EditRejectedException($"{type.ToDisplayString()} has no public instance members to extract.");
        }

        var missing = names.Where(n => !candidates.Any(c => c.Name == n || (c is IPropertySymbol { IsIndexer: true } && n is "this" or "this[]"))).ToArray();
        return missing.Length == 0
            ? candidates.Where(c => names.Contains(c.Name) || (c is IPropertySymbol { IsIndexer: true } && (names.Contains("this") || names.Contains("this[]")))).ToList()
            : throw new EditRejectedException($"Not public instance members of {type.Name}: {string.Join(", ", missing)}. Candidates: {string.Join(", ", candidates.Select(c => c.Name).Distinct())}");
    }

    private static string BuildInterface(string name, TypeDeclarationSyntax type, List<ISymbol> members, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        builder.Append("public interface ").Append(name).Append(type.TypeParameterList?.ToString());
        foreach (var constraint in type.ConstraintClauses)
        {
            builder.Append(' ').Append(constraint.ToString());
        }

        builder.Append("\n{\n");
        var first = true;
        foreach (var member in members)
        {
            var syntax = member.DeclaringSyntaxReferences.Select(r => r.GetSyntax(cancellationToken)).FirstOrDefault();
            var signature = syntax switch
            {
                MethodDeclarationSyntax method => $"{method.ReturnType} {method.Identifier}{method.TypeParameterList}{method.ParameterList}{Constraints(method.ConstraintClauses)};",
                PropertyDeclarationSyntax property => $"{property.Type} {property.Identifier} {Accessors((IPropertySymbol)member)}",
                IndexerDeclarationSyntax indexer => $"{indexer.Type} this{indexer.ParameterList} {Accessors((IPropertySymbol)member)}",
                VariableDeclaratorSyntax { Parent.Parent: EventFieldDeclarationSyntax field } => $"event {field.Declaration.Type} {member.Name};",
                EventDeclarationSyntax @event => $"event {@event.Type} {@event.Identifier};",
                _ => null,
            };
            if (signature is null)
            {
                continue;
            }

            if (!first)
            {
                builder.Append('\n');
            }

            first = false;
            foreach (var line in DocumentationLines(syntax!))
            {
                builder.Append("    ").Append(line).Append('\n');
            }

            builder.Append("    ").Append(signature).Append('\n');
        }

        return builder.Append('}').ToString();
    }

    private static string Constraints(SyntaxList<TypeParameterConstraintClauseSyntax> clauses) =>
        string.Concat(clauses.Select(c => " " + c.ToString()));

    private static string Accessors(IPropertySymbol property)
    {
        var accessors = new List<string>();
        if (property.GetMethod is { DeclaredAccessibility: Accessibility.Public })
        {
            accessors.Add("get;");
        }

        if (property.SetMethod is { DeclaredAccessibility: Accessibility.Public } setter)
        {
            accessors.Add(setter.IsInitOnly ? "init;" : "set;");
        }

        return "{ " + string.Join(' ', accessors) + " }";
    }

    /// <summary>The member's /// comment lines, trimmed.</summary>
    private static IEnumerable<string> DocumentationLines(SyntaxNode member)
    {
        var declaration = member is VariableDeclaratorSyntax { Parent.Parent: { } field } ? field : member;
        var comment = declaration.GetLeadingTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        return comment.IsKind(SyntaxKind.None)
            ? []
            : comment.ToFullString().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l.StartsWith("///", StringComparison.Ordinal) ? l : "/// " + l);
    }

    /// <summary>Adds the interface after the existing base types, keeping the line break before the body.</summary>
    private static TypeDeclarationSyntax AddBaseType(TypeDeclarationSyntax declaration, BaseTypeSyntax baseType)
    {
        if (declaration.BaseList is { } list)
        {
            var last = list.Types.Last();
            var types = list.Types.Replace(last, last.WithoutTrailingTrivia()).Select(t => (BaseTypeSyntax)t).Append(baseType.WithTrailingTrivia(last.GetTrailingTrivia()));
            var separators = list.Types.GetSeparators().Append(SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space));
            return declaration.WithBaseList(list.WithTypes(SyntaxFactory.SeparatedList(types, separators)));
        }

        SyntaxToken header = declaration.ParameterList?.CloseParenToken ?? declaration.TypeParameterList?.GreaterThanToken ?? declaration.Identifier;
        var trailing = header.TrailingTrivia;
        var withoutTrivia = declaration.ReplaceToken(header, header.WithTrailingTrivia());
        var baseList = SyntaxFactory.BaseList(SyntaxFactory.SingletonSeparatedList(baseType.WithTrailingTrivia(trailing)))
            .WithColonToken(SyntaxFactory.Token(SyntaxKind.ColonToken).WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(SyntaxFactory.Space));
        return withoutTrivia.WithBaseList(baseList);
    }

    /// <summary>The new file: the original file's usings and namespace (file-scoped or block, as the original).</summary>
    private static string BuildFile(CompilationUnitSyntax root, TypeDeclarationSyntax type, string interfaceText, string newline)
    {
        var builder = new StringBuilder();
        foreach (var directive in root.Usings.Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)))
        {
            builder.Append(directive.WithoutTrivia().ToString()).Append(newline);
        }

        var namespaces = type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()).ToArray();
        var innerUsings = type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().SelectMany(n => n.Usings).Select(u => u.WithoutTrivia().ToString()).ToArray();
        if (root.Usings.Count > 0)
        {
            builder.Append(newline);
        }

        if (namespaces.Length == 0)
        {
            return builder.Append(Normalize(interfaceText, newline)).Append(newline).ToString();
        }

        var namespaceName = string.Join('.', namespaces);
        if (type.Ancestors().OfType<FileScopedNamespaceDeclarationSyntax>().Any())
        {
            builder.Append("namespace ").Append(namespaceName).Append(';').Append(newline).Append(newline);
            foreach (var directive in innerUsings)
            {
                builder.Append(directive).Append(newline);
            }

            return builder.Append(innerUsings.Length > 0 ? newline : string.Empty).Append(Normalize(interfaceText, newline)).Append(newline).ToString();
        }

        builder.Append("namespace ").Append(namespaceName).Append(newline).Append('{').Append(newline);
        foreach (var directive in innerUsings)
        {
            builder.Append("    ").Append(directive).Append(newline);
        }

        return builder.Append(innerUsings.Length > 0 ? newline : string.Empty)
            .Append(Indent(interfaceText, "    ", newline)).Append(newline).Append('}').Append(newline).ToString();
    }

    private static string Indent(string text, string indentation, string newline) =>
        string.Join(newline, text.Split('\n').Select(l => l.Length == 0 ? l : indentation + l));

    private static string Normalize(string text, string newline) => text.Replace("\n", newline, StringComparison.Ordinal);

    private static string DetectNewLine(SyntaxNode root) =>
        root.DescendantTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia)).ToString() is { Length: > 0 } eol ? eol : Environment.NewLine;
}
