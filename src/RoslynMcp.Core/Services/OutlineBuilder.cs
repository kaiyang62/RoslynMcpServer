using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

/// <summary>Builds a file outline from syntax alone: fast, and works even without references.</summary>
internal static partial class OutlineBuilder
{
    public static IReadOnlyList<OutlineNode> Build(SyntaxNode root) => Members(root).ToArray();

    private static IEnumerable<OutlineNode> Members(SyntaxNode container)
    {
        var members = container switch
        {
            CompilationUnitSyntax unit => unit.Members,
            BaseNamespaceDeclarationSyntax ns => ns.Members,
            TypeDeclarationSyntax type => type.Members,
            _ => default,
        };

        if (container is EnumDeclarationSyntax enumeration)
        {
            foreach (var member in enumeration.Members)
            {
                yield return Node("enum member", member.Identifier.Text, member.Identifier.Text, member, []);
            }

            yield break;
        }

        foreach (var member in members)
        {
            foreach (var node in ToNodes(member))
            {
                yield return node;
            }
        }
    }

    private static IEnumerable<OutlineNode> ToNodes(MemberDeclarationSyntax member)
    {
        var mods = member.Modifiers.Count > 0 ? member.Modifiers.ToString() + " " : string.Empty;
        switch (member)
        {
            case BaseNamespaceDeclarationSyntax ns:
                yield return Node("namespace", ns.Name.ToString(), null, ns, Members(ns).ToArray());
                break;
            case ExtensionBlockDeclarationSyntax extension:
                var receiver = $"extension{extension.TypeParameterList}{extension.ParameterList}";
                yield return Node("extension", receiver, $"{receiver} {extension.ConstraintClauses}", extension, Members(extension).ToArray());
                break;
            case BaseTypeDeclarationSyntax type:
                var keyword = type switch
                {
                    RecordDeclarationSyntax record => record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record struct" : "record",
                    TypeDeclarationSyntax declaration => declaration.Keyword.Text,
                    EnumDeclarationSyntax enumeration => enumeration.EnumKeyword.Text,
                    _ => type.Kind().ToString(),
                };
                var typeParameters = (type as TypeDeclarationSyntax)?.TypeParameterList?.ToString() ?? string.Empty;
                var parameters = (type as TypeDeclarationSyntax)?.ParameterList?.ToString() ?? string.Empty;
                var bases = type.BaseList is null ? string.Empty : " " + type.BaseList;
                yield return Node(keyword, type.Identifier.Text + typeParameters, $"{mods}{keyword} {type.Identifier}{typeParameters}{parameters}{bases}", type, Members(type).ToArray());
                break;
            case DelegateDeclarationSyntax @delegate:
                yield return Node("delegate", @delegate.Identifier.Text, $"{mods}delegate {@delegate.ReturnType} {@delegate.Identifier}{@delegate.TypeParameterList}{@delegate.ParameterList}", @delegate, []);
                break;
            case MethodDeclarationSyntax method:
                yield return Node("method", method.Identifier.Text, $"{mods}{method.ReturnType} {method.Identifier}{method.TypeParameterList}{method.ParameterList}", method, []);
                break;
            case ConstructorDeclarationSyntax constructor:
                yield return Node("constructor", constructor.Identifier.Text, $"{mods}{constructor.Identifier}{constructor.ParameterList}", constructor, []);
                break;
            case DestructorDeclarationSyntax destructor:
                yield return Node("destructor", "~" + destructor.Identifier.Text, $"~{destructor.Identifier}()", destructor, []);
                break;
            case PropertyDeclarationSyntax property:
                yield return Node("property", property.Identifier.Text, $"{mods}{property.Type} {property.Identifier}", property, []);
                break;
            case IndexerDeclarationSyntax indexer:
                yield return Node("indexer", "this[]", $"{mods}{indexer.Type} this{indexer.ParameterList}", indexer, []);
                break;
            case EventDeclarationSyntax @event:
                yield return Node("event", @event.Identifier.Text, $"{mods}event {@event.Type} {@event.Identifier}", @event, []);
                break;
            case EventFieldDeclarationSyntax eventField:
                foreach (var variable in eventField.Declaration.Variables)
                {
                    yield return Node("event", variable.Identifier.Text, $"{mods}event {eventField.Declaration.Type} {variable.Identifier}", eventField, []);
                }

                break;
            case FieldDeclarationSyntax field:
                var kind = field.Modifiers.Any(SyntaxKind.ConstKeyword) ? "constant" : "field";
                foreach (var variable in field.Declaration.Variables)
                {
                    yield return Node(kind, variable.Identifier.Text, $"{mods}{field.Declaration.Type} {variable.Identifier}", field, []);
                }

                break;
            case OperatorDeclarationSyntax @operator:
                yield return Node("operator", "operator " + @operator.OperatorToken.Text, $"{mods}{@operator.ReturnType} operator {@operator.OperatorToken}{@operator.ParameterList}", @operator, []);
                break;
            case ConversionOperatorDeclarationSyntax conversion:
                yield return Node("operator", $"{conversion.ImplicitOrExplicitKeyword.Text} operator {conversion.Type}", $"{mods}{conversion.ImplicitOrExplicitKeyword} operator {conversion.Type}{conversion.ParameterList}", conversion, []);
                break;
            default:
                break;
        }
    }

    private static OutlineNode Node(string kind, string name, string? signature, SyntaxNode node, IReadOnlyList<OutlineNode> children)
    {
        var span = node.GetLocation().GetLineSpan();
        return new OutlineNode(
            kind,
            name,
            signature is null ? null : WhitespaceRegex().Replace(signature, " ").Trim(),
            span.StartLinePosition.Line + 1,
            span.EndLinePosition.Line + 1,
            children);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
