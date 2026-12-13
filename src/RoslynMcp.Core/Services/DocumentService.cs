using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

/// <inheritdoc cref="IDocumentService"/>
public sealed class DocumentService(ISolutionProvider solutionProvider, IFileSystem fileSystem, IAnalyzerService? analyzers = null) : IDocumentService
{
    public async Task<DocumentOutline> GetOutlineAsync(string filePath, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(filePath);
        SyntaxNode root;
        var document = await TryFindDocumentAsync(fullPath, cancellationToken).ConfigureAwait(false);
        if (document is not null)
        {
            root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
        }
        else if (fileSystem.FileExists(fullPath))
        {
            root = await CSharpSyntaxTree.ParseText(fileSystem.ReadAllText(fullPath), path: fullPath, cancellationToken: cancellationToken)
                .GetRootAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            throw new DocumentNotFoundException($"'{filePath}' does not exist.");
        }

        return new DocumentOutline(fullPath, OutlineBuilder.Build(root));
    }

    public async Task<DiagnosticsReport> GetDiagnosticsAsync(DiagnosticsRequest request, CancellationToken cancellationToken)
    {
        var minimum = ParseSeverity(request.MinimumSeverity);
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var found = new List<(Diagnostic Diagnostic, string Project)>();
        var runAnalyzers = (request.IncludeAnalyzers || request.IncludeCodeStyle) && analyzers is not null;

        if (request.FilePath is { Length: > 0 } filePath)
        {
            foreach (var document in DocumentLocator.GetAll(solution, filePath))
            {
                var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                found.AddRange(model!.GetDiagnostics(cancellationToken: cancellationToken).Select(d => (d, document.Project.Name)));
                if (runAnalyzers)
                {
                    var analyzerDiagnostics = await analyzers!.GetDiagnosticsAsync(document.Project, document, null, request.IncludeCodeStyle, cancellationToken).ConfigureAwait(false);
                    found.AddRange(analyzerDiagnostics.Select(d => (d, document.Project.Name)));
                }
            }
        }
        else
        {
            var projects = request.ProjectName is { Length: > 0 } name ? FindProjects(solution, name) : solution.Projects.ToArray();
            foreach (var project in projects)
            {
                var diagnostics = await ProjectDiagnosticsAsync(project, runAnalyzers ? analyzers : null, request.IncludeCodeStyle, cancellationToken).ConfigureAwait(false);
                found.AddRange(diagnostics.Select(d => (d, project.Name)));
            }
        }

        var ids = request.DiagnosticIds is { Count: > 0 } wanted ? wanted.ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        return Report(found.Where(f => f.Diagnostic.Severity >= minimum && !f.Diagnostic.IsSuppressed && (ids is null || ids.Contains(f.Diagnostic.Id))),
            request.Limit, request.Offset, request.IncludeSource);
    }

    internal static async Task<IEnumerable<Diagnostic>> ProjectDiagnosticsAsync(Project project, IAnalyzerService? analyzers, bool includeCodeStyle, CancellationToken cancellationToken)
    {
        var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        var diagnostics = compilation!.GetDiagnostics(cancellationToken);
        return analyzers is null ? diagnostics
            : diagnostics.Concat(await analyzers.GetDiagnosticsAsync(project, null, null, includeCodeStyle, cancellationToken).ConfigureAwait(false));
    }

    internal static DiagnosticsReport Report(IEnumerable<(Diagnostic Diagnostic, string Project)> found, int limit, int offset, bool includeSource)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        // The same diagnostic reported by several frameworks of one file is listed once, naming every project.
        var merged = found
            .GroupBy(f => (f.Diagnostic.Id, f.Diagnostic.Severity, f.Diagnostic.Location.SourceTree?.FilePath, f.Diagnostic.Location.SourceSpan, Message: f.Diagnostic.GetMessage(CultureInfo.InvariantCulture)))
            .Select(g => (Diagnostic: g.First().Diagnostic, Projects: g.Select(f => f.Project).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()))
            .OrderByDescending(d => d.Diagnostic.Severity)
            .ThenBy(d => d.Diagnostic.Location.SourceTree?.FilePath, StringComparer.Ordinal)
            .ThenBy(d => d.Diagnostic.Location.SourceSpan.Start)
            .ToArray();
        limit = Math.Max(1, limit);
        return new DiagnosticsReport(
            merged.Count(d => d.Diagnostic.Severity == DiagnosticSeverity.Error),
            merged.Count(d => d.Diagnostic.Severity == DiagnosticSeverity.Warning),
            merged.Length,
            merged.Skip(offset).Take(limit).Select(d => new DiagnosticInfo(
                d.Diagnostic.Id,
                d.Diagnostic.Severity.ToString(),
                d.Diagnostic.GetMessage(CultureInfo.InvariantCulture),
                d.Diagnostic.Location.IsInSource ? SymbolMapper.ToLocation(d.Diagnostic.Location, includeLineText: includeSource) : null,
                d.Projects)).ToArray(),
            Truncated: merged.Length - offset > limit);
    }

    private async Task<Document?> TryFindDocumentAsync(string fullPath, CancellationToken cancellationToken)
    {
        try
        {
            var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
            return DocumentLocator.Find(solution, fullPath);
        }
        catch (WorkspaceNotLoadedException)
        {
            return null;
        }
    }

    /// <summary>Matches "Lib(net8.0)" exactly, "Lib" to every framework of Lib, or a .csproj path.</summary>
    internal static Project[] FindProjects(Solution solution, string nameOrPath)
    {
        var exact = solution.Projects.Where(p => string.Equals(p.Name, nameOrPath, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length > 0)
        {
            return exact;
        }

        var matches = solution.Projects
            .Where(p => p.Name.StartsWith(nameOrPath + "(", StringComparison.OrdinalIgnoreCase)
                || (p.FilePath is not null && nameOrPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && PathUtilities.Comparer.Equals(p.FilePath, Path.GetFullPath(nameOrPath))))
            .ToArray();
        return matches.Length > 0
            ? matches
            : throw new DocumentNotFoundException($"Project '{nameOrPath}' is not loaded. Loaded projects: {string.Join(", ", solution.Projects.Select(p => p.Name))}");
    }

    private static DiagnosticSeverity ParseSeverity(string value) =>
        Enum.TryParse<DiagnosticSeverity>(value, ignoreCase: true, out var severity)
            ? severity
            : throw new ArgumentException($"Unknown severity '{value}'. Use Error, Warning, Info or Hidden.", nameof(value));
}
