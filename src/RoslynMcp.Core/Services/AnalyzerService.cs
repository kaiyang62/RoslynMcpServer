using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.Editing;

namespace RoslynMcp.Core.Services;

public interface IAnalyzerService
{
    /// <summary>
    /// The analyzers a build of <paramref name="project"/> runs: those from its packages and targeting packs, the
    /// SDK's .NET (CA) analyzers when enabled, and the IDE code-style analyzers when EnforceCodeStyleInBuild is true
    /// or <paramref name="includeCodeStyle"/> asks for them.
    /// </summary>
    ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(Project project, bool includeCodeStyle = false);

    /// <summary>
    /// Runs the analyzers on one document (optionally one span of it) or, with no document, the whole project.
    /// Severities follow .editorconfig and the SDK's AnalysisLevel; suppressed diagnostics are dropped.
    /// </summary>
    Task<IReadOnlyList<Diagnostic>> GetDiagnosticsAsync(Project project, Document? document, TextSpan? span, bool includeCodeStyle, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IAnalyzerService"/>
public sealed class AnalyzerService(CodeActionCatalog catalog) : IAnalyzerService
{
    /// <summary>"Analyzer threw an exception": IDE-only analyzers may need services an in-memory workspace lacks.</summary>
    private const string AnalyzerExceptionId = "AD0001";

    public ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(Project project, bool includeCodeStyle = false)
    {
        var analyzers = project.AnalyzerReferences.SelectMany(r => SafeGetAnalyzers(r));
        if (includeCodeStyle || EnforcesCodeStyle(project))
        {
            analyzers = analyzers.Concat(catalog.CodeStyleAnalyzers);
        }

        return [.. analyzers.DistinctBy(a => a.GetType().FullName, StringComparer.Ordinal)];
    }

    public async Task<IReadOnlyList<Diagnostic>> GetDiagnosticsAsync(Project project, Document? document, TextSpan? span, bool includeCodeStyle, CancellationToken cancellationToken)
    {
        var analyzers = GetAnalyzers(project, includeCodeStyle);
        if (analyzers.IsEmpty)
        {
            return [];
        }

        var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new DocumentNotFoundException($"Project {project.Name} has no compilation.");
        var options = new CompilationWithAnalyzersOptions(project.AnalyzerOptions, onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false);
        var withAnalyzers = compilation.WithAnalyzers(analyzers, options);

        IEnumerable<Diagnostic> diagnostics;
        if (document is null)
        {
            diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var tree = await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new DocumentNotFoundException($"'{document.FilePath}' has no syntax tree.");
            var model = compilation.GetSemanticModel(tree);
            var syntax = await withAnalyzers.GetAnalyzerSyntaxDiagnosticsAsync(tree, cancellationToken).ConfigureAwait(false);
            var semantic = await withAnalyzers.GetAnalyzerSemanticDiagnosticsAsync(model, span, cancellationToken).ConfigureAwait(false);
            diagnostics = syntax.Concat(semantic);
            if (span is { } filter)
            {
                diagnostics = diagnostics.Where(d => d.Location.SourceSpan.IntersectsWith(filter));
            }
        }

        return diagnostics.Where(d => !d.IsSuppressed && d.Id != AnalyzerExceptionId).ToArray();
    }

    private static bool EnforcesCodeStyle(Project project) =>
        project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.EnforceCodeStyleInBuild", out var value)
        && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>An analyzer assembly that cannot load (e.g. built for a newer Roslyn) must not hide the others.</summary>
    private static ImmutableArray<DiagnosticAnalyzer> SafeGetAnalyzers(AnalyzerReference reference)
    {
        try
        {
            return reference.GetAnalyzers(LanguageNames.CSharp);
        }
        catch (Exception ex) when (ex is FileLoadException or FileNotFoundException or BadImageFormatException or TypeLoadException or InvalidOperationException)
        {
            return [];
        }
    }
}
