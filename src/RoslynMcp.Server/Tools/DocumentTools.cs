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
    [Description("Compiler errors and warnings, computed in memory in seconds instead of running dotnet build/msbuild. Pass filePath right after editing a file to check just that file (fastest); projectName for one project; neither for the whole solution. Picks up unsaved-to-workspace edits on disk automatically. includeAnalyzers=true also runs the analyzers a build runs: the SDK's CA rules (per AnalysisLevel/AnalysisMode), analyzer packages (StyleCop, xUnit, ...), and IDE code-style rules when EnforceCodeStyleInBuild is set; severities follow .editorconfig. Fix them with get_code_actions or fix_all.")]
    public Task<DiagnosticsReport> GetDiagnosticsAsync(
        [Description("Absolute path of a .cs file to check.")] string? filePath = null,
        [Description("Project name (as in get_workspace_info) or .csproj path to check.")] string? projectName = null,
        [Description("Lowest severity to include: Error, Warning (default), Info or Hidden.")] string minimumSeverity = "Warning",
        [Description("Maximum diagnostics returned (default 100); counts are always complete.")] int limit = 100,
        [Description("Also run code analyzers (CA rules, analyzer packages; slower than compiler-only).")] bool includeAnalyzers = false,
        [Description("Also run the IDE code-style analyzers (IDExxxx) even if the project does not enforce them in build.")] bool includeCodeStyle = false,
        [Description("Only report these diagnostic IDs, e.g. [\"CA1822\", \"IDE0005\"].")] string[]? diagnosticIds = null,
        [Description("Skip this many matching diagnostics.")] int offset = 0,
        [Description("Include the source line in each location.")] bool includeSource = true,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => documents.GetDiagnosticsAsync(new DiagnosticsRequest(filePath, projectName, minimumSeverity, limit, includeAnalyzers, includeCodeStyle, diagnosticIds, offset, includeSource), cancellationToken));
}
