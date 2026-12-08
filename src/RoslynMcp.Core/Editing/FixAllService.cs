using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Editing;

/// <param name="DiagnosticId">The diagnostic to fix everywhere, e.g. "CS8019", "CA1822", "IDE0005".</param>
/// <param name="Scope">"document", "project" or "solution".</param>
/// <param name="FilePath">The document (document scope), or a file of the project (project scope).</param>
/// <param name="ProjectName">The project (project scope), instead of a file.</param>
/// <param name="Title">Which fix to apply when several are offered (as listed by get_code_actions); defaults to the first.</param>
public sealed record FixAllRequest(string DiagnosticId, string Scope = "document", string? FilePath = null, string? ProjectName = null, string? Title = null);

public interface IFixAllService
{
    /// <summary>Applies one code fix to every occurrence of a diagnostic in a document, project or the solution.</summary>
    Task<EditResult> FixAllAsync(FixAllRequest request, EditOptions options, CancellationToken cancellationToken);
}

/// <summary>Runs Roslyn's "Fix all occurrences" for compiler and analyzer diagnostics.</summary>
public sealed class FixAllService(
    ISolutionProvider solutionProvider,
    CodeActionCatalog catalog,
    IAnalyzerService analyzers,
    ISolutionChangeApplier applier) : IFixAllService
{
    public async Task<EditResult> FixAllAsync(FixAllRequest request, EditOptions options, CancellationToken cancellationToken)
    {
        var scope = ParseScope(request.Scope);
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var requestedId = request.DiagnosticId.Trim();
        var id = FixableId(requestedId);

        var diagnostics = await CollectAsync(solution, request, scope, id, cancellationToken).ConfigureAwait(false);
        var first = diagnostics.SelectMany(d => d.Value).FirstOrDefault()
            ?? throw new EditRejectedException($"No {requestedId} diagnostics found in the requested {request.Scope}. Check the ID with get_diagnostics (includeAnalyzers/includeCodeStyle for CA/IDE rules).");
        var document = solution.GetDocument(first.Location.SourceTree)!;

        var (fixer, action) = await FindFixAsync(document, first, request.Title, cancellationToken).ConfigureAwait(false);
        var provider = fixer.GetFixAllProvider()
            ?? throw new EditRejectedException($"The fix '{action.Title}' for {id} does not support fixing all occurrences; use apply_code_action per occurrence.");
        if (!provider.GetSupportedFixAllScopes().Contains(scope))
        {
            throw new EditRejectedException($"The fix '{action.Title}' for {id} cannot fix a whole {request.Scope}. Supported: {string.Join(", ", provider.GetSupportedFixAllScopes())}.");
        }

        var context = new FixAllContext(document, fixer, scope, action.EquivalenceKey, [id], new PrecomputedDiagnostics(diagnostics), cancellationToken);
        var fixAll = await provider.GetFixAsync(context).ConfigureAwait(false)
            ?? throw new EditRejectedException($"'{action.Title}' produced no changes.");
        var operations = await fixAll.GetOperationsAsync(cancellationToken).ConfigureAwait(false);
        var changed = operations.OfType<ApplyChangesOperation>().FirstOrDefault()?.ChangedSolution
            ?? throw new EditRejectedException($"'{action.Title}' produced no changes.");

        var count = diagnostics.Sum(d => d.Value.Length);
        var files = diagnostics.Values.SelectMany(d => d).Select(d => d.Location.SourceTree?.FilePath).Distinct(PathUtilities.Comparer).Count();
        return await applier.ApplyAsync(solution, changed, $"Fix all '{action.Title}': {count} {requestedId} occurrence(s) in {files} file(s)", options, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The occurrences to fix, by document. A file compiled for several frameworks is fixed once, through the first
    /// framework that reports the diagnostic there.
    /// </summary>
    private async Task<Dictionary<DocumentId, ImmutableArray<Diagnostic>>> CollectAsync(Solution solution, FixAllRequest request, FixAllScope scope, string id, CancellationToken cancellationToken)
    {
        IReadOnlyList<Project> projects;
        Document? only = null;
        switch (scope)
        {
            case FixAllScope.Document:
                only = DocumentLocator.Get(solution, request.FilePath ?? throw new ArgumentException("filePath is required for scope 'document'.", nameof(request)));
                projects = DocumentLocator.GetAll(solution, request.FilePath).Select(d => d.Project).ToArray();
                break;
            case FixAllScope.Project when request.ProjectName is { Length: > 0 } name:
                projects = DocumentService.FindProjects(solution, name);
                break;
            case FixAllScope.Project:
                projects = DocumentLocator.GetAll(solution, request.FilePath ?? throw new ArgumentException("projectName or filePath is required for scope 'project'.", nameof(request)))
                    .Select(d => d.Project).ToArray();
                break;
            default:
                projects = solution.Projects.ToArray();
                break;
        }

        var byDocument = new Dictionary<DocumentId, ImmutableArray<Diagnostic>>();
        var fixedFiles = new HashSet<string>(PathUtilities.Comparer);
        foreach (var project in projects)
        {
            var documentsInProject = only is null
                ? project.Documents.Where(d => d.FilePath is not null).ToArray()
                : project.Documents.Where(d => d.FilePath is not null && PathUtilities.Comparer.Equals(d.FilePath, only.FilePath)).ToArray();
            var pending = documentsInProject.Where(d => !fixedFiles.Contains(d.FilePath!)).ToDictionary(d => d.FilePath!, d => d, PathUtilities.Comparer);
            if (pending.Count == 0)
            {
                continue;
            }

            var found = new List<Diagnostic>();
            var target = only is null ? null : pending.Values.Single();
            if (target is null)
            {
                var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                found.AddRange(compilation!.GetDiagnostics(cancellationToken).Where(d => d.Id == id));
            }
            else
            {
                var model = await target.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                found.AddRange(model!.GetDiagnostics(cancellationToken: cancellationToken).Where(d => d.Id == id));
            }

            if (!IsCompilerDiagnostic(id))
            {
                var analyzed = await analyzers.GetDiagnosticsAsync(project, target, null, includeCodeStyle: true, cancellationToken).ConfigureAwait(false);
                found.AddRange(analyzed.Where(d => d.Id == id));
            }

            foreach (var group in found.Where(d => d.Location.IsInSource && !d.IsSuppressed).GroupBy(d => d.Location.SourceTree!.FilePath, PathUtilities.Comparer))
            {
                if (pending.TryGetValue(group.Key, out var document))
                {
                    byDocument[document.Id] = [.. group.DistinctBy(d => d.Location.SourceSpan)];
                    fixedFiles.Add(group.Key);
                }
            }
        }

        return byDocument;
    }

    private async Task<(CodeFixProvider Fixer, CodeAction Action)> FindFixAsync(Document document, Diagnostic diagnostic, string? title, CancellationToken cancellationToken)
    {
        var offered = new List<(CodeFixProvider Fixer, CodeAction Action)>();
        foreach (var fixer in catalog.FixesFor(diagnostic.Id, document.Project))
        {
            var registered = new List<CodeAction>();
            try
            {
                await fixer.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => registered.Add(a), cancellationToken)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
            }

            offered.AddRange(Leaves(registered).Select(a => (fixer, a)));
        }

        if (offered.Count == 0)
        {
            throw new EditRejectedException($"No code fix is available for {diagnostic.Id}.");
        }

        if (title is null)
        {
            return offered[0];
        }

        var match = offered.FirstOrDefault(o => string.Equals(o.Action.Title, title, StringComparison.Ordinal));
        match = match.Action is not null ? match : offered.FirstOrDefault(o => string.Equals(o.Action.Title, title, StringComparison.OrdinalIgnoreCase));
        return match.Action is not null
            ? match
            : throw new EditRejectedException($"No fix titled '{title}' for {diagnostic.Id}. Available: {string.Join(" | ", offered.Select(o => o.Action.Title).Distinct())}");
    }

    private static IEnumerable<CodeAction> Leaves(IEnumerable<CodeAction> actions) =>
        actions.Where(a => a is not CodeActionWithOptions).SelectMany(a => a.NestedActions.Length > 0 ? Leaves(a.NestedActions) : [a]);

    /// <summary>
    /// Unnecessary usings (IDE0005, and the compiler's CS8019) are fixed through a hidden companion diagnostic the
    /// same analyzer reports at each using.
    /// </summary>
    internal static string FixableId(string id) =>
        id.Equals("IDE0005", StringComparison.OrdinalIgnoreCase) || id.Equals("CS8019", StringComparison.OrdinalIgnoreCase)
            ? RemoveUnnecessaryImportsFixableId
            : id;

    internal const string RemoveUnnecessaryImportsFixableId = "RemoveUnnecessaryImportsFixable";

    private static bool IsCompilerDiagnostic(string id) => id.StartsWith("CS", StringComparison.OrdinalIgnoreCase) && id.Skip(2).All(char.IsDigit);

    private static FixAllScope ParseScope(string scope) => scope.Trim().ToUpperInvariant() switch
    {
        "DOCUMENT" or "FILE" => FixAllScope.Document,
        "PROJECT" => FixAllScope.Project,
        "SOLUTION" => FixAllScope.Solution,
        _ => throw new ArgumentException($"Unknown scope '{scope}'. Use document, project or solution.", nameof(scope)),
    };

    private sealed class PrecomputedDiagnostics(Dictionary<DocumentId, ImmutableArray<Diagnostic>> byDocument) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(byDocument.TryGetValue(document.Id, out var found) ? found : []);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>([]);

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(byDocument.Where(d => d.Key.ProjectId == project.Id).SelectMany(d => d.Value).ToArray());
    }
}
