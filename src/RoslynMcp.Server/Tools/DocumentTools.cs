using Microsoft.Extensions.Logging;
using System.ComponentModel;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Server.Tools;

[McpServerToolType]
public sealed class DocumentTools(IDocumentService documents, ILogger<DocumentTools> logger)
{
    [McpServerTool(Name = "get_document_outline", Title = "File outline", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the namespaces, types and members declared in a C# file with signatures and line ranges, without reading the whole file. Works for files outside the solution too.")]
    public Task<DocumentOutline> GetDocumentOutlineAsync(
        [Description("Absolute path of the .cs file.")] string filePath,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => documents.GetOutlineAsync(filePath, cancellationToken));

    [McpServerTool(Name = "get_diagnostics", Title = "Compiler diagnostics", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Compiler errors and warnings, computed in memory in seconds instead of running dotnet build/msbuild. Pass filePath right after editing a file to check just that file (fastest); projectName for one project; neither for the whole solution. Picks up unsaved-to-workspace edits on disk automatically. Analyzer (IDE/CA) diagnostics are not included.")]
    public Task<DiagnosticsReport> GetDiagnosticsAsync(
        [Description("Absolute path of a .cs file to check.")] string? filePath = null,
        [Description("Project name (as in get_workspace_info) or .csproj path to check.")] string? projectName = null,
        [Description("Lowest severity to include: Error, Warning (default), Info or Hidden.")] string minimumSeverity = "Warning",
        [Description("Maximum diagnostics returned (default 100); counts are always complete.")] int limit = 100,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => documents.GetDiagnosticsAsync(new DiagnosticsRequest(filePath, projectName, minimumSeverity, limit), cancellationToken));
}
