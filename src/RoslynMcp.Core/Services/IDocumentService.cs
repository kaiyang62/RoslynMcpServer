using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Services;

/// <summary>
/// Which diagnostics to compute. With <see cref="FilePath"/>, only that file is analysed, which is the
/// fast way to check an edit. With <see cref="ProjectName"/>, one project; with neither, everything.
/// </summary>
public sealed record DiagnosticsRequest(string? FilePath = null, string? ProjectName = null, string MinimumSeverity = "Warning", int Limit = 200);

public interface IDocumentService
{
    Task<DocumentOutline> GetOutlineAsync(string filePath, CancellationToken cancellationToken);

    Task<DiagnosticsReport> GetDiagnosticsAsync(DiagnosticsRequest request, CancellationToken cancellationToken);
}
