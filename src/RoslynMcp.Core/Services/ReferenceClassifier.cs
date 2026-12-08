using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynMcp.Core.Services;

/// <summary>Classifies how a reference uses its symbol, from the syntax around it.</summary>
public static class ReferenceClassifier
{
    public const string Read = "read";
    public const string Write = "write";
    public const string ReadWrite = "readwrite";
    public const string Invocation = "invocation";
    public const string MethodGroup = "methodgroup";
    public const string Creation = "creation";
    public const string TypeUsage = "type";
    public const string Inheritance = "inheritance";
    public const string Attribute = "attribute";
    public const string NameOf = "nameof";
    public const string Using = "using";
    public const string Documentation = "documentation";

    public static IReadOnlyList<string> All { get; } =
        [Read, Write, ReadWrite, Invocation, MethodGroup, Creation, TypeUsage, Inheritance, Attribute, NameOf, Using, Documentation];

    public static string Classify(Location location, ISymbol symbol)
    {
        if (location.SourceTree?.GetRoot().FindNode(location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true) is not { } node)
        {
            return Read;
        }

        if (node.IsPartOfStructuredTrivia())
        {
            return Documentation;
        }

        if (node.FirstAncestorOrSelf<UsingDirectiveSyntax>() is not null)
        {
            return Using;
        }

        if (IsInNameOf(node))
        {
            return NameOf;
        }

        if (node.FirstAncestorOrSelf<AttributeSyntax>() is { } attribute && attribute.Name.Span.Contains(node.Span))
        {
            return Attribute;
        }

        // The whole expression naming the symbol: "x", "this.x", "a.b.x", "a?.x".
        var expression = node;
        while (expression.Parent is MemberAccessExpressionSyntax member && member.Name == expression
            || expression.Parent is QualifiedNameSyntax qualified && qualified.Right == expression
            || expression.Parent is MemberBindingExpressionSyntax
            || expression.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == expression
            || expression.Parent is GenericNameSyntax
            || expression.Parent is AliasQualifiedNameSyntax)
        {
            expression = expression.Parent;
        }

        if (expression.Parent is BaseObjectCreationExpressionSyntax || node is BaseObjectCreationExpressionSyntax
            || expression.Parent is ConstructorInitializerSyntax || node is ConstructorInitializerSyntax)
        {
            return Creation;
        }

        if (expression.FirstAncestorOrSelf<BaseTypeSyntax>() is { } baseType && baseType.Type.Span.Contains(node.Span))
        {
            return Inheritance;
        }

        if (expression.Parent is InvocationExpressionSyntax invocation && invocation.Expression == expression)
        {
            return Invocation;
        }

        switch (expression.Parent)
        {
            case AssignmentExpressionSyntax assignment when assignment.Left == expression:
                return assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ? Write : ReadWrite;
            case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression }:
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression }:
                return ReadWrite;
            case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                return Write;
            case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword):
                return ReadWrite;
            case ArgumentSyntax { Parent: TupleExpressionSyntax tuple } when IsDeconstructionTarget(tuple):
                return Write;
            default:
                break;
        }

        return symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor } => Creation,
            IMethodSymbol => MethodGroup,
            ITypeSymbol or INamespaceSymbol => TypeUsage,
            _ => Read,
        };
    }

    private static bool IsInNameOf(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" } && i.ArgumentList.Span.Contains(node.Span));

    private static bool IsDeconstructionTarget(TupleExpressionSyntax tuple)
    {
        SyntaxNode current = tuple;
        while (current.Parent is ArgumentSyntax { Parent: TupleExpressionSyntax outer })
        {
            current = outer;
        }

        return current.Parent is AssignmentExpressionSyntax assignment && assignment.Left == current;
    }
}
