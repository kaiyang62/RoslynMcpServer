using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Editing;

/// <summary>
/// A position or selection in a file. Lines and columns are 1-based. Without a column the whole line is used;
/// with EndLine (and optionally EndColumn) it is a selection, as needed by e.g. "Extract method".
/// </summary>
public sealed record CodeActionRequest(string FilePath, int Line, int? Column = null, int? EndLine = null, int? EndColumn = null);

/// <param name="Title">Pass this to apply_code_action.</param>
/// <param name="Kind">"fix" (resolves a diagnostic) or "refactoring".</param>
/// <param name="DiagnosticId">For fixes, the diagnostic it resolves.</param>
public sealed record CodeActionInfo(string Title, string Kind, string? DiagnosticId);

public interface ICodeActionService
{
    Task<IReadOnlyList<CodeActionInfo>> GetCodeActionsAsync(CodeActionRequest request, CancellationToken cancellationToken);

    Task<EditResult> ApplyCodeActionAsync(CodeActionRequest request, string title, EditOptions options, CancellationToken cancellationToken);
}

/// <summary>Lists and applies Roslyn's light-bulb actions (refactorings and code fixes) without an IDE.</summary>
public sealed class CodeActionService(ISolutionProvider solutionProvider, CodeActionCatalog catalog, ISolutionChangeApplier applier, IAnalyzerService? analyzers = null) : ICodeActionService
{
    public async Task<IReadOnlyList<CodeActionInfo>> GetCodeActionsAsync(CodeActionRequest request, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var actions = await CollectAsync(solution, request, cancellationToken).ConfigureAwait(false);
        return actions.Select(a => a.Info).ToArray();
    }

    public async Task<EditResult> ApplyCodeActionAsync(CodeActionRequest request, string title, EditOptions options, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var actions = await CollectAsync(solution, request, cancellationToken).ConfigureAwait(false);
        var index = actions.FindIndex(a => string.Equals(a.Info.Title, title, StringComparison.Ordinal));
        index = index >= 0 ? index : actions.FindIndex(a => string.Equals(a.Info.Title, title, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            var available = actions.Count == 0 ? "none" : string.Join(" | ", actions.Select(a => a.Info.Title));
            throw new EditRejectedException($"No code action titled '{title}' at {Path.GetFileName(request.FilePath)}:{request.Line}. Available: {available}");
        }

        var match = actions[index];
        var operations = await match.Action.GetOperationsAsync(cancellationToken).ConfigureAwait(false);
        var changed = operations.OfType<ApplyChangesOperation>().FirstOrDefault()?.ChangedSolution
            ?? throw new EditRejectedException($"'{title}' does not change code (it may need an interactive dialog).");
        return await applier.ApplyAsync(solution, changed, $"Applied '{match.Info.Title}'", options, null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<(CodeActionInfo Info, CodeAction Action)>> CollectAsync(Solution solution, CodeActionRequest request, CancellationToken cancellationToken)
    {
        var document = DocumentLocator.Get(solution, request.FilePath);
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var (span, lines) = ToSpans(text, request);
        var found = new List<(CodeActionInfo Info, CodeAction Action)>();

        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        var diagnostics = model!.GetDiagnostics(lines, cancellationToken).Where(d => d.Location.IsInSource).ToList();
        if (analyzers is not null)
        {
            // Analyzer diagnostics (CA, IDE, packages) at any severity, as the light bulb offers fixes for hidden ones too.
            diagnostics.AddRange(await analyzers.GetDiagnosticsAsync(document.Project, document, lines, includeCodeStyle: true, cancellationToken).ConfigureAwait(false));
        }

        foreach (var diagnostic in diagnostics)
        {
            foreach (var fixer in catalog.FixesFor(diagnostic.Id, document.Project))
            {
                var registered = new List<CodeAction>();
                await RunSafelyAsync(() => fixer.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => registered.Add(a), cancellationToken))).ConfigureAwait(false);
                var reportedId = diagnostic.Id == FixAllService.RemoveUnnecessaryImportsFixableId ? "IDE0005" : diagnostic.Id;
                found.AddRange(Flatten(registered).Select(a => (new CodeActionInfo(a.Title, "fix", reportedId), a)));
            }
        }

        foreach (var provider in catalog.Refactorings)
        {
            var registered = new List<CodeAction>();
            await RunSafelyAsync(() => provider.ComputeRefactoringsAsync(new CodeRefactoringContext(document, span, registered.Add, cancellationToken))).ConfigureAwait(false);
            found.AddRange(Flatten(registered).Select(a => (new CodeActionInfo(a.Title, "refactoring", null), a)));
        }

        return found.DistinctBy(f => f.Info.Title, StringComparer.Ordinal).ToList();
    }

    /// <summary>Groups ("Generate type" &gt; variants) are flattened; actions that need a dialog are skipped.</summary>
    private static IEnumerable<CodeAction> Flatten(IEnumerable<CodeAction> actions)
    {
        foreach (var action in actions)
        {
            if (action is CodeActionWithOptions)
            {
                continue;
            }

            if (action.NestedActions.Length > 0)
            {
                foreach (var nested in Flatten(action.NestedActions))
                {
                    yield return nested;
                }
            }
            else
            {
                yield return action;
            }
        }
    }

    /// <summary>A provider failing (e.g. needing an IDE-only service) must not hide the others.</summary>
    private static async Task RunSafelyAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Ignored on purpose; see summary.
        }
    }

    private static (TextSpan Span, TextSpan Lines) ToSpans(SourceText text, CodeActionRequest request)
    {
        if (request.Line < 1 || request.Line > text.Lines.Count)
        {
            throw new EditRejectedException($"Line {request.Line} is outside the file ({text.Lines.Count} lines).");
        }

        var startLine = text.Lines[request.Line - 1];
        var endLine = text.Lines[Math.Clamp(request.EndLine ?? request.Line, request.Line, text.Lines.Count) - 1];
        var start = request.Column is { } column
            ? Math.Min(startLine.Start + Math.Max(column - 1, 0), startLine.End)
            : startLine.Start + (startLine.ToString().Length - startLine.ToString().TrimStart().Length);
        int end;
        if (request.EndLine is not null)
        {
            end = request.EndColumn is { } endColumn ? Math.Min(endLine.Start + Math.Max(endColumn - 1, 0), endLine.End) : endLine.End;
        }
        else
        {
            end = request.Column is not null ? start : startLine.End;
        }

        return (TextSpan.FromBounds(start, Math.Max(start, end)), TextSpan.FromBounds(startLine.Start, endLine.End));
    }
}
