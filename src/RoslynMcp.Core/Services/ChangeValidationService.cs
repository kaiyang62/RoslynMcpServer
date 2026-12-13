using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

public sealed record ProposedChange(string FilePath, string NewText);

public sealed record ChangeValidation(string[] AffectedProjects, DiagnosticsReport Introduced, DiagnosticsReport Resolved)
{
    public bool Valid => Introduced.ErrorCount == 0;
}

public interface IChangeValidationService
{
    Task<ChangeValidation> ValidateAsync(IReadOnlyList<ProposedChange> changes, bool includeAffectedProjects, bool includeAnalyzers,
        int limit, int offset, bool includeSource, CancellationToken cancellationToken);
}

public sealed class ChangeValidationService(ISolutionProvider provider, IAnalyzerService analyzers) : IChangeValidationService
{
    public async Task<ChangeValidation> ValidateAsync(IReadOnlyList<ProposedChange> changes, bool includeAffectedProjects, bool includeAnalyzers,
        int limit, int offset, bool includeSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentOutOfRangeException.ThrowIfZero(changes.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var original = await provider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var proposed = original;
        var affected = new HashSet<ProjectId>();
        var paths = new HashSet<string>(PathUtilities.Comparer);
        foreach (var change in changes)
        {
            ArgumentNullException.ThrowIfNull(change);
            ArgumentException.ThrowIfNullOrWhiteSpace(change.FilePath);
            ArgumentNullException.ThrowIfNull(change.NewText);
            if (!paths.Add(Path.GetFullPath(change.FilePath)))
            {
                throw new ArgumentException($"Duplicate change for '{change.FilePath}'.", nameof(changes));
            }

            foreach (var document in DocumentLocator.GetAll(original, change.FilePath))
            {
                var oldText = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                proposed = proposed.WithDocumentText(document.Id, SourceText.From(change.NewText, oldText.Encoding, oldText.ChecksumAlgorithm));
                affected.Add(document.Project.Id);
            }
        }

        if (includeAffectedProjects)
        {
            var graph = original.GetProjectDependencyGraph();
            foreach (var id in affected.ToArray())
            {
                affected.UnionWith(graph.GetProjectsThatTransitivelyDependOnThisProject(id));
            }
        }

        var introduced = new List<(Diagnostic, string)>();
        var resolved = new List<(Diagnostic, string)>();
        var projects = affected.Select(id => original.GetProject(id)!).OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
        foreach (var project in projects)
        {
            var before = await CollectAsync(project).ConfigureAwait(false);
            var after = await CollectAsync(proposed.GetProject(project.Id)!).ConfigureAwait(false);
            foreach (var key in before.Keys.Union(after.Keys))
            {
                var oldItems = before.GetValueOrDefault(key) ?? [];
                var newItems = after.GetValueOrDefault(key) ?? [];
                introduced.AddRange(newItems.Skip(oldItems.Length).Select(d => (d, project.Name)));
                resolved.AddRange(oldItems.Skip(newItems.Length).Select(d => (d, project.Name)));
            }
        }

        return new ChangeValidation(projects.Select(p => p.Name).ToArray(),
            DocumentService.Report(introduced, limit, offset, includeSource),
            DocumentService.Report(resolved, limit, offset, includeSource));

        async Task<Dictionary<DiagnosticKey, Diagnostic[]>> CollectAsync(Project project)
        {
            var diagnostics = await DocumentService.ProjectDiagnosticsAsync(project, includeAnalyzers ? analyzers : null, false, cancellationToken).ConfigureAwait(false);
            return diagnostics.Where(d => !d.IsSuppressed && d.Severity >= DiagnosticSeverity.Warning)
                .GroupBy(d => Key(d, cancellationToken)).ToDictionary(g => g.Key, g => g.ToArray());
        }
    }

    private readonly record struct DiagnosticKey(string? File, string? Member, string Id, DiagnosticSeverity Severity, string Message);

    // Match repeated diagnostics within their declaration, even after insertions move it down the file.
    private static DiagnosticKey Key(Diagnostic diagnostic, CancellationToken cancellationToken)
    {
        var tree = diagnostic.Location.SourceTree;
        var token = tree?.GetRoot(cancellationToken).FindToken(diagnostic.Location.SourceSpan.Start);
        var owners = token?.Parent?.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().Select(member => member switch
        {
            BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
            BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
            MethodDeclarationSyntax method => method.Identifier.ValueText + method.ParameterList.WithoutTrivia(),
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            BaseFieldDeclarationSyntax field => string.Join(",", field.Declaration.Variables.Select(v => v.Identifier.ValueText)),
            _ => member.GetType().Name,
        });
        return new DiagnosticKey(tree?.FilePath, owners is null ? null : string.Join(".", owners), diagnostic.Id,
            diagnostic.Severity, diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }
}
