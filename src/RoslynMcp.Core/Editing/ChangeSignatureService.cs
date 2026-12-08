using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Editing;

/// <summary>
/// One parameter of the new signature, in order. An existing parameter is named by <see cref="Name"/> alone; a new
/// one also gives <see cref="Type"/>, and either <see cref="CallSiteValue"/> (passed by every existing call) or
/// <see cref="DefaultValue"/> (existing calls omit it).
/// </summary>
public sealed record SignatureParameter(string Name, string? Type = null, string? DefaultValue = null, string? CallSiteValue = null);

public interface IChangeSignatureService
{
    /// <summary>
    /// Reorders, removes and adds parameters of a method or constructor, in its declaration, every override,
    /// implementation and interface declaration it belongs to, and at every call site.
    /// </summary>
    Task<EditResult> ChangeSignatureAsync(SymbolQuery query, IReadOnlyList<SignatureParameter> parameters, EditOptions options, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IChangeSignatureService"/>
public sealed partial class ChangeSignatureService(ISolutionProvider solutionProvider, ISymbolResolver resolver, ISolutionChangeApplier applier) : IChangeSignatureService
{
    public async Task<EditResult> ChangeSignatureAsync(SymbolQuery query, IReadOnlyList<SignatureParameter> parameters, EditOptions options, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var method = SelectMethod(await resolver.ResolveAsync(solution, query, cancellationToken).ConfigureAwait(false));
        var plan = Plan(method, parameters);
        var related = await RelatedMethodsAsync(method, solution, cancellationToken).ConfigureAwait(false);

        var edits = new Dictionary<string, List<Edit>>(PathUtilities.Comparer);
        var warnings = new List<string>();
        var callSites = new HashSet<(string, TextSpan)>();
        foreach (var symbol in related)
        {
            foreach (var reference in symbol.DeclaringSyntaxReferences)
            {
                AddEdit(edits, reference.SyntaxTree.FilePath, new Edit(reference.Span, EditKind.Declaration, 0, []));
            }

            foreach (var found in await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken).ConfigureAwait(false))
            {
                foreach (var location in found.Locations.Where(l => l.Location.IsInSource && !l.IsImplicit))
                {
                    var tree = location.Location.SourceTree!;
                    var node = (await tree.GetRootAsync(cancellationToken).ConfigureAwait(false)).FindNode(location.Location.SourceSpan, getInnermostNodeForTie: true);
                    if (CallArguments(node) is { } arguments)
                    {
                        var model = await location.Document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                        var offset = IsReducedExtensionCall(arguments, model!, cancellationToken) ? 1 : 0;
                        var names = ((IMethodSymbol)found.Definition).Parameters.Select(p => p.Name).ToArray();
                        AddEdit(edits, tree.FilePath, new Edit(arguments.Span, EditKind.Arguments, offset, names));
                        callSites.Add((tree.FilePath, arguments.Span));
                    }
                    else if (IsMethodGroup(node))
                    {
                        warnings.Add($"Not updated (method group used as a delegate): {Path.GetFileName(tree.FilePath)}:{location.Location.GetLineSpan().StartLinePosition.Line + 1}");
                    }
                }
            }
        }

        var changed = solution;
        foreach (var (path, fileEdits) in edits)
        {
            var document = solution.GetDocument(solution.GetDocumentIdsWithFilePath(path).First())!;
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var nodes = new Dictionary<SyntaxNode, Edit>();
            foreach (var edit in fileEdits.DistinctBy(e => (e.Span, e.Kind)))
            {
                var node = edit.Kind == EditKind.Declaration
                    ? ParameterListOf(root!.FindNode(edit.Span, getInnermostNodeForTie: true))?.Parent
                    : root!.FindNode(edit.Span, getInnermostNodeForTie: true).AncestorsAndSelf().FirstOrDefault(n => n.Span == edit.Span && n is BaseArgumentListSyntax or AttributeArgumentListSyntax);
                if (node is not null)
                {
                    nodes[node] = edit;
                }
            }

            var newRoot = root!.ReplaceNodes(nodes.Keys, (original, rewritten) => nodes[original].Kind == EditKind.Declaration
                ? RewriteDeclaration(rewritten, plan)
                : RewriteArguments(rewritten, plan, nodes[original]));
            changed = changed.WithDocumentSyntaxRoot(document.Id, newRoot);
        }

        var signature = string.Join(", ", parameters.Select(p => p.Type is null ? p.Name : $"{p.Type} {p.Name}"));
        var result = await applier.ApplyAsync(
            solution,
            changed,
            $"Changed {method.ToDisplayString()} to ({signature}): {related.Count} declaration(s), {callSites.Count} call site(s)",
            options,
            null,
            cancellationToken).ConfigureAwait(false);
        return warnings.Count == 0 ? result : result with { Warnings = [.. result.Warnings, .. warnings] };
    }

    private static IMethodSymbol SelectMethod(IReadOnlyList<ISymbol> symbols)
    {
        var methods = symbols.OfType<IMethodSymbol>().Where(m => m.MethodKind is MethodKind.Ordinary or MethodKind.Constructor).ToArray();
        return methods.Length switch
        {
            1 when methods[0].Locations.Any(l => l.IsInSource) => methods[0],
            1 => throw new EditRejectedException($"{methods[0].ToDisplayString()} is defined in metadata and cannot be changed."),
            0 => throw new EditRejectedException("Change signature works on methods and constructors."),
            _ => throw new EditRejectedException($"The name matches {methods.Length} overloads ({string.Join(", ", methods.Take(6).Select(m => m.ToDisplayString()))}). Name one with its parameter types, e.g. 'Place(int, string)'."),
        };
    }

    /// <summary>The new parameter order as indexes into the old list (-1 for a new parameter).</summary>
    private static List<Slot> Plan(IMethodSymbol method, IReadOnlyList<SignatureParameter> parameters)
    {
        var slots = new List<Slot>();
        var used = new HashSet<int>();
        foreach (var parameter in parameters)
        {
            var index = method.Parameters.IndexOf(method.Parameters.FirstOrDefault(p => p.Name == parameter.Name.TrimStart('@'))!);
            if (parameter.Type is null)
            {
                if (index < 0)
                {
                    throw new EditRejectedException($"{method.Name} has no parameter '{parameter.Name}'. Give a type to add a new parameter. Current: ({string.Join(", ", method.Parameters.Select(p => p.Name))}).");
                }

                if (!used.Add(index))
                {
                    throw new EditRejectedException($"Parameter '{parameter.Name}' is listed twice.");
                }

                slots.Add(new Slot(index, null));
                continue;
            }

            if (index >= 0)
            {
                throw new EditRejectedException($"'{parameter.Name}' already exists; to keep it, give only its name (changing a parameter's type is not supported).");
            }

            if (!SyntaxFacts.IsValidIdentifier(parameter.Name.TrimStart('@')))
            {
                throw new EditRejectedException($"'{parameter.Name}' is not a valid parameter name.");
            }

            if (parameter.CallSiteValue is null && parameter.DefaultValue is null)
            {
                throw new EditRejectedException($"New parameter '{parameter.Name}' needs a callSiteValue (the argument existing calls pass) or a defaultValue.");
            }

            slots.Add(new Slot(-1, parameter));
        }

        if (method.IsExtensionMethod && (slots.Count == 0 || slots[0].OldIndex != 0))
        {
            throw new EditRejectedException($"The 'this' parameter of extension method {method.Name} must stay first.");
        }

        return slots;
    }

    /// <summary>The method plus every override, implementation and interface/base declaration linked to it.</summary>
    private static async Task<List<IMethodSymbol>> RelatedMethodsAsync(IMethodSymbol method, Solution solution, CancellationToken cancellationToken)
    {
        var result = new List<IMethodSymbol>();
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var pending = new Queue<IMethodSymbol>([method]);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (!seen.Add(current.OriginalDefinition))
            {
                continue;
            }

            if (!current.Locations.Any(l => l.IsInSource))
            {
                throw new EditRejectedException($"{method.Name} is tied to {current.ToDisplayString()}, which is defined in metadata; its signature cannot change.");
            }

            result.Add((IMethodSymbol)current.OriginalDefinition);
            var linked = new List<ISymbol>();
            if (current.OverriddenMethod is { } overridden)
            {
                linked.Add(overridden);
            }

            linked.AddRange(current.ExplicitInterfaceImplementations);
            if (current.ContainingType is { } type)
            {
                linked.AddRange(type.AllInterfaces.SelectMany(i => i.GetMembers(current.Name))
                    .Where(m => SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(m), current)));
            }

            if (current.ContainingType?.TypeKind == TypeKind.Interface)
            {
                linked.AddRange(await SymbolFinder.FindImplementationsAsync(current, solution, cancellationToken: cancellationToken).ConfigureAwait(false));
            }

            if (current.IsVirtual || current.IsAbstract || current.IsOverride)
            {
                linked.AddRange(await SymbolFinder.FindOverridesAsync(current, solution, cancellationToken: cancellationToken).ConfigureAwait(false));
            }

            if (current.PartialImplementationPart is { } implementation)
            {
                linked.Add(implementation);
            }

            foreach (var next in linked.OfType<IMethodSymbol>())
            {
                pending.Enqueue(next);
            }
        }

        return result;
    }

    private static BaseParameterListSyntax? ParameterListOf(SyntaxNode node) => node.AncestorsAndSelf().Select(n => n switch
    {
        BaseMethodDeclarationSyntax method => method.ParameterList,
        TypeDeclarationSyntax { ParameterList: { } primary } => primary,
        LocalFunctionStatementSyntax local => local.ParameterList,
        _ => (BaseParameterListSyntax?)null,
    }).FirstOrDefault(p => p is not null);

    private static SyntaxNode? CallArguments(SyntaxNode node)
    {
        var expression = node;
        while (expression.Parent is MemberAccessExpressionSyntax member && member.Name == expression
            || expression.Parent is MemberBindingExpressionSyntax
            || expression.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == expression
            || expression.Parent is GenericNameSyntax
            || expression.Parent is QualifiedNameSyntax qualified && qualified.Right == expression)
        {
            expression = expression.Parent;
        }

        return expression switch
        {
            _ when expression.Parent is InvocationExpressionSyntax invocation && invocation.Expression == expression => invocation.ArgumentList,
            _ when expression.Parent is ObjectCreationExpressionSyntax { ArgumentList: { } list } creation && creation.Type == expression => list,
            _ when expression.Parent is AttributeSyntax attribute => attribute.ArgumentList ?? (SyntaxNode?)null,
            _ when expression.Parent is PrimaryConstructorBaseTypeSyntax primary => primary.ArgumentList,
            ImplicitObjectCreationExpressionSyntax implicitCreation => implicitCreation.ArgumentList,
            ObjectCreationExpressionSyntax { ArgumentList: { } list } => list,
            ConstructorInitializerSyntax initializer => initializer.ArgumentList,
            _ => node.FirstAncestorOrSelf<ConstructorInitializerSyntax>() is { } initializer && initializer.ThisOrBaseKeyword.Span.Contains(node.Span) ? initializer.ArgumentList : null,
        };
    }

    private static bool IsMethodGroup(SyntaxNode node) =>
        node.Parent is not InvocationExpressionSyntax && node.FirstAncestorOrSelf<InvocationExpressionSyntax>(i => i.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" }) is null
        && !node.IsPartOfStructuredTrivia() && node is IdentifierNameSyntax or GenericNameSyntax;

    private static bool IsReducedExtensionCall(SyntaxNode arguments, SemanticModel model, CancellationToken cancellationToken) =>
        arguments.Parent is InvocationExpressionSyntax invocation
        && model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { ReducedFrom: not null };

    /// <summary>New parameter list; single-line &lt;param&gt; docs follow the new order and removed ones go.</summary>
    private static SyntaxNode RewriteDeclaration(SyntaxNode declaration, List<Slot> plan)
    {
        var list = ParameterListOf(declaration)!;
        var oldNames = list.Parameters.Select(p => p.Identifier.ValueText).ToArray();
        var updated = declaration.ReplaceNode(list, RewriteParameters(list, plan));
        var newNames = plan.Select(s => s.OldIndex >= 0 && s.OldIndex < oldNames.Length ? oldNames[s.OldIndex] : null).OfType<string>().ToArray();
        var leading = updated.GetLeadingTrivia();
        if (!leading.Any(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)) || oldNames.SequenceEqual(newNames))
        {
            return updated;
        }

        var lines = leading.ToFullString().Split('\n').ToList();
        var paramLines = lines
            .Select((line, index) => (Line: line, Index: index, Match: ParamDocRegex().Match(line)))
            .Where(l => l.Match.Success)
            .ToArray();
        if (paramLines.Length == 0)
        {
            return updated;
        }

        var byName = paramLines.GroupBy(l => l.Match.Groups[1].Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Line, StringComparer.Ordinal);
        var reordered = newNames.Where(byName.ContainsKey).Select(n => byName[n]).ToArray();
        var first = paramLines[0].Index;
        foreach (var index in paramLines.Select(l => l.Index).OrderByDescending(i => i))
        {
            lines.RemoveAt(index);
        }

        lines.InsertRange(first, reordered);
        return updated.WithLeadingTrivia(SyntaxFactory.ParseLeadingTrivia(string.Join('\n', lines)));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*///\s*<param\s+name\s*=\s*""([^""]+)""\s*>.*</param>\s*\r?$")]
    private static partial System.Text.RegularExpressions.Regex ParamDocRegex();

    private static BaseParameterListSyntax RewriteParameters(BaseParameterListSyntax list, List<Slot> plan)
    {
        var old = list.Parameters;
        var parameters = plan.Select((slot, i) =>
        {
            var parameter = slot.OldIndex >= 0
                ? old[slot.OldIndex]
                : SyntaxFactory.Parameter(SyntaxFactory.Identifier(slot.New!.Name))
                    .WithType(SyntaxFactory.ParseTypeName(slot.New.Type!).WithTrailingTrivia(SyntaxFactory.Space))
                    .WithDefault(slot.New.DefaultValue is { } value
                        ? SyntaxFactory.EqualsValueClause(SyntaxFactory.Token(SyntaxKind.EqualsToken).WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(SyntaxFactory.Space), SyntaxFactory.ParseExpression(value))
                        : null);
            return parameter.WithLeadingTrivia(SlotTrivia(old, i)).WithTrailingTrivia(LastTrivia(old, i, plan.Count));
        }).ToArray();
        return list.WithParameters(SyntaxFactory.SeparatedList(parameters, Separators(old.GetSeparators(), parameters.Length)));
    }

    /// <summary>Maps each argument to its old parameter, then emits them in the new order; once one is omitted, later ones are named.</summary>
    private static SyntaxNode RewriteArguments(SyntaxNode list, List<Slot> plan, Edit edit)
    {
        if (list is AttributeArgumentListSyntax attributeList)
        {
            var positional = attributeList.Arguments.Where(a => a.NameEquals is null).ToList();
            var properties = attributeList.Arguments.Where(a => a.NameEquals is not null).ToList();
            var mapped = Reorder(positional, a => a.NameColon?.Name.Identifier.ValueText, plan, edit, (name, expression) =>
                SyntaxFactory.AttributeArgument(null, name is null ? null : NameColon(name), expression), (a, name) => a.WithNameColon(NameColon(name)));
            var combined = mapped.Concat(properties).ToArray();
            var all = combined.Select((a, i) => a.WithLeadingTrivia(SlotTrivia(attributeList.Arguments, i)).WithTrailingTrivia(LastTrivia(attributeList.Arguments, i, combined.Length))).ToArray();
            return attributeList.WithArguments(SyntaxFactory.SeparatedList(all, Separators(attributeList.Arguments.GetSeparators(), all.Length)));
        }

        var argumentList = (BaseArgumentListSyntax)list;
        var arguments = Reorder(argumentList.Arguments.ToList(), a => a.NameColon?.Name.Identifier.ValueText, plan, edit, (name, expression) =>
            SyntaxFactory.Argument(name is null ? null : NameColon(name), default, expression), (a, name) => a.WithNameColon(NameColon(name)));
        var withTrivia = arguments.Select((a, i) => a.WithLeadingTrivia(SlotTrivia(argumentList.Arguments, i)).WithTrailingTrivia(LastTrivia(argumentList.Arguments, i, arguments.Count))).ToArray();
        return argumentList.WithArguments(SyntaxFactory.SeparatedList(withTrivia, Separators(argumentList.Arguments.GetSeparators(), withTrivia.Length)));
    }

    private static List<T> Reorder<T>(
        List<T> arguments,
        Func<T, string?> nameOf,
        List<Slot> plan,
        Edit edit,
        Func<IdentifierNameSyntax?, ExpressionSyntax, T> create,
        Func<T, IdentifierNameSyntax, T> withName)
        where T : SyntaxNode
    {
        var offset = edit.Offset;
        var lastIndex = Math.Max(0, edit.ParameterNames.Count - 1);
        // Old parameter index -> its arguments (several for an expanded params array). Positional arguments come first.
        var byIndex = new Dictionary<int, List<T>>();
        var named = new Dictionary<string, T>(StringComparer.Ordinal);
        var position = offset;
        foreach (var argument in arguments)
        {
            if (nameOf(argument) is { } name)
            {
                named[name] = argument;
                continue;
            }

            var index = Math.Min(position++, lastIndex);
            if (!byIndex.TryGetValue(index, out var list))
            {
                byIndex[index] = list = [];
            }

            list.Add(argument);
        }

        var result = new List<T>();
        var mustName = false;
        foreach (var slot in plan)
        {
            if (slot.OldIndex == 0 && offset == 1)
            {
                continue; // The receiver of a reduced extension call.
            }

            if (slot.OldIndex < 0)
            {
                if (slot.New!.CallSiteValue is { } value)
                {
                    result.Add(create(mustName ? SyntaxFactory.IdentifierName(slot.New.Name) : null, SyntaxFactory.ParseExpression(value)));
                }
                else
                {
                    mustName = true;
                }

                continue;
            }

            var parameterName = slot.OldIndex < edit.ParameterNames.Count ? edit.ParameterNames[slot.OldIndex] : null;
            if (parameterName is not null && named.Remove(parameterName, out var namedArgument))
            {
                result.Add(namedArgument);
                mustName = true;
                continue;
            }

            if (byIndex.TryGetValue(slot.OldIndex, out var positional))
            {
                result.AddRange(mustName && positional.Count == 1 && parameterName is not null
                    ? [withName(positional[0], SyntaxFactory.IdentifierName(parameterName))]
                    : positional);
            }
            else
            {
                mustName = true; // An optional parameter the call left out.
            }
        }

        // Named arguments left over were for removed parameters: dropped.
        return result;
    }

    /// <summary>The closing trivia (e.g. a line break before ')') stays at the end of the list.</summary>
    private static SyntaxTriviaList LastTrivia<T>(SeparatedSyntaxList<T> old, int index, int count)
        where T : SyntaxNode =>
        index == count - 1 && old.Count > 0 ? old[^1].GetTrailingTrivia() : default;

    private static SyntaxTriviaList SlotTrivia<T>(SeparatedSyntaxList<T> old, int index)
        where T : SyntaxNode =>
        old.Count == 0 ? default : old[Math.Min(index, old.Count - 1)].GetLeadingTrivia();

    /// <summary>Reuses the original separators' trivia (", " or ",\n    ") for every separator.</summary>
    private static IEnumerable<SyntaxToken> Separators(IEnumerable<SyntaxToken> original, int count)
    {
        var template = original.FirstOrDefault();
        var trailing = template.IsKind(SyntaxKind.None) ? SyntaxFactory.TriviaList(SyntaxFactory.Space) : template.TrailingTrivia;
        return Enumerable.Range(0, Math.Max(0, count - 1)).Select(_ => SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(trailing));
    }

    private static NameColonSyntax NameColon(IdentifierNameSyntax name) =>
        SyntaxFactory.NameColon(name).WithTrailingTrivia(SyntaxFactory.Space);

    private static void AddEdit(Dictionary<string, List<Edit>> edits, string path, Edit edit)
    {
        if (!edits.TryGetValue(path, out var list))
        {
            edits[path] = list = [];
        }

        list.Add(edit);
    }

    private enum EditKind
    {
        Declaration,
        Arguments,
    }

    /// <param name="Offset">1 for a reduced extension-method call, whose receiver is the first parameter.</param>
    /// <param name="ParameterNames">The called method's own parameter names (an implementation may rename them).</param>
    private sealed record Edit(TextSpan Span, EditKind Kind, int Offset, IReadOnlyList<string> ParameterNames);

    private sealed record Slot(int OldIndex, SignatureParameter? New);
}
