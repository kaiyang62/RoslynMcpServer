using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

public interface IFlowAnalysisService
{
    /// <summary>Data flow (and, for statements, control flow) of the statements or expression in a line range.</summary>
    Task<FlowAnalysis> AnalyzeAsync(string filePath, int startLine, int endLine, int? startColumn, int? endColumn, CancellationToken cancellationToken);
}

/// <summary>Roslyn's data-flow and control-flow analysis for a selection, as used by "Extract method".</summary>
public sealed class FlowAnalysisService(ISolutionProvider solutionProvider) : IFlowAnalysisService
{
    public async Task<FlowAnalysis> AnalyzeAsync(string filePath, int startLine, int endLine, int? startColumn, int? endColumn, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var document = DocumentLocator.Get(solution, filePath);
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        var span = ToSpan(text, startLine, endLine, startColumn, endColumn);

        var statements = SelectStatements(root!, span);
        if (statements.Length > 0)
        {
            var dataFlow = model!.AnalyzeDataFlow(statements[0], statements[^1]);
            var controlFlow = model.AnalyzeControlFlow(statements[0], statements[^1]);
            return Build(document.FilePath!, statements[0], statements[^1], $"{statements.Length} statement(s)", dataFlow, controlFlow);
        }

        var expression = root!.FindNode(span, getInnermostNodeForTie: true).FirstAncestorOrSelf<ExpressionSyntax>(e => e.Span.Contains(span) || span.Contains(e.Span))
            ?? throw new ArgumentException($"Lines {startLine}-{endLine} contain no complete statement or expression inside a member body.", nameof(startLine));
        while (expression.Parent is ExpressionSyntax parent && !span.Contains(expression.Span) && parent.Span.Contains(span))
        {
            expression = parent;
        }

        return Build(document.FilePath!, expression, expression, "expression", model!.AnalyzeDataFlow(expression), null);
    }

    /// <summary>The consecutive statements of one block that lie inside the span (the innermost block that has any).</summary>
    private static StatementSyntax[] SelectStatements(SyntaxNode root, TextSpan span)
    {
        var candidates = root.DescendantNodes(span)
            .OfType<StatementSyntax>()
            .Where(s => span.Contains(s.Span) && s.Parent is BlockSyntax or SwitchSectionSyntax or GlobalStatementSyntax)
            .ToArray();
        if (candidates.Length == 0)
        {
            return [];
        }

        // Outermost statements first: a selection of an if-statement includes its body.
        var outermost = candidates.Where(s => !candidates.Any(o => o != s && o.Span.Contains(s.Span))).ToArray();
        var parent = outermost[0].Parent is GlobalStatementSyntax ? outermost[0].Parent!.Parent : outermost[0].Parent;
        return outermost
            .Where(s => (s.Parent is GlobalStatementSyntax ? s.Parent.Parent : s.Parent) == parent)
            .OrderBy(s => s.SpanStart)
            .ToArray();
    }

    private static FlowAnalysis Build(string filePath, SyntaxNode first, SyntaxNode last, string analyzed, DataFlowAnalysis? dataFlow, ControlFlowAnalysis? controlFlow)
    {
        var start = first.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var end = last.GetLocation().GetLineSpan().EndLinePosition.Line + 1;
        var data = dataFlow is { Succeeded: true }
            ? new DataFlowInfo(
                Names(dataFlow.DataFlowsIn),
                Names(dataFlow.DataFlowsOut),
                Names(dataFlow.VariablesDeclared),
                Names(dataFlow.ReadInside),
                Names(dataFlow.WrittenInside),
                Names(dataFlow.ReadOutside),
                Names(dataFlow.WrittenOutside),
                Names(dataFlow.AlwaysAssigned),
                Names(dataFlow.Captured),
                Names(dataFlow.CapturedInside),
                Names(dataFlow.UnsafeAddressTaken),
                dataFlow.ReadInside.Concat(dataFlow.WrittenInside).Any(s => s is IParameterSymbol { IsThis: true }))
            : null;

        ControlFlowInfo? control = null;
        if (controlFlow is { Succeeded: true })
        {
            control = new ControlFlowInfo(
                controlFlow.StartPointIsReachable,
                controlFlow.EndPointIsReachable,
                controlFlow.ExitPoints.Select(Describe).ToArray(),
                controlFlow.EntryPoints.Select(Describe).ToArray(),
                controlFlow.ReturnStatements.Length);
        }

        return new FlowAnalysis(filePath, start, end, analyzed, data, control, Summarize(data, control));
    }

    /// <summary>What "Extract method" would need: parameters, returned values, and whether jumps leave the selection.</summary>
    private static string Summarize(DataFlowInfo? data, ControlFlowInfo? control)
    {
        if (data is null)
        {
            return "Data flow could not be analysed for this selection.";
        }

        var parts = new List<string>
        {
            data.DataFlowsIn.Count == 0 ? "needs no inputs" : $"inputs: {string.Join(", ", data.DataFlowsIn)}",
            data.DataFlowsOut.Count == 0 ? "no values flow out" : $"outputs: {string.Join(", ", data.DataFlowsOut)}",
        };
        if (data.UsesThis)
        {
            parts.Add("uses instance members");
        }

        if (control is not null && control.ExitPoints.Count > 0)
        {
            parts.Add($"{control.ExitPoints.Count} jump(s) leave the selection");
        }

        if (control is { EndPointIsReachable: false })
        {
            parts.Add("never completes normally");
        }

        return string.Join("; ", parts) + ".";
    }

    private static string Describe(SyntaxNode node) =>
        $"line {node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {node.ToString().Split('\n')[0].Trim()}";

    private static string[] Names(IEnumerable<ISymbol> symbols) =>
        symbols.Select(s => s switch
        {
            IParameterSymbol { IsThis: true } => "this",
            ILocalSymbol local => $"{local.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {local.Name}",
            IParameterSymbol parameter => $"{parameter.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {parameter.Name}",
            _ => s.Name,
        }).Distinct(StringComparer.Ordinal).ToArray();

    private static TextSpan ToSpan(SourceText text, int startLine, int endLine, int? startColumn, int? endColumn)
    {
        if (startLine < 1 || startLine > text.Lines.Count || endLine < startLine)
        {
            throw new ArgumentException($"Invalid line range {startLine}-{endLine} (the file has {text.Lines.Count} lines).", nameof(startLine));
        }

        var first = text.Lines[startLine - 1];
        var last = text.Lines[Math.Min(endLine, text.Lines.Count) - 1];
        var start = startColumn is { } c ? Math.Min(first.Start + Math.Max(c - 1, 0), first.End) : first.Start;
        var end = endColumn is { } e ? Math.Min(last.Start + Math.Max(e - 1, 0), last.End) : last.End;
        return TextSpan.FromBounds(start, Math.Max(start, end));
    }
}
