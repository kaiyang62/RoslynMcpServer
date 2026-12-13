using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

/// <summary>
/// Which diagnostics to compute. With <see cref="FilePath"/>, only that file is analysed, which is the
/// fast way to check an edit. With <see cref="ProjectName"/>, one project; with neither, everything.
/// </summary>
/// <param name="IncludeAnalyzers">Also run the analyzers a build runs (CA, package analyzers, IDE rules when enforced in build).</param>
/// <param name="IncludeCodeStyle">Also run the IDE code-style analyzers even when the project does not enforce them in build.</param>
/// <param name="DiagnosticIds">Only report these IDs (e.g. "CA1822", "IDE0005").</param>
public sealed record DiagnosticsRequest(
    string? FilePath = null,
    string? ProjectName = null,
    string MinimumSeverity = "Warning",
    int Limit = 200,
    bool IncludeAnalyzers = false,
    bool IncludeCodeStyle = false,
    IReadOnlyList<string>? DiagnosticIds = null,
    int Offset = 0,
    bool IncludeSource = true);

public interface IDocumentService
{
    Task<DocumentOutline> GetOutlineAsync(string filePath, CancellationToken cancellationToken);

    Task<DiagnosticsReport> GetDiagnosticsAsync(DiagnosticsRequest request, CancellationToken cancellationToken);
}
