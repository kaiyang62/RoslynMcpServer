using Microsoft.Extensions.Logging;
using System.ComponentModel;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Server.Tools;

[McpServerToolType]
public sealed class AnalysisTools(IStackTraceService stackTraces, ICodeAnalysisService analysis, IFlowAnalysisService flow, ILogger<AnalysisTools> logger)
{
    [McpServerTool(Name = "resolve_stack_trace", Title = "Resolve stack trace", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Maps each frame of a .NET exception stack trace to the method and source line in this solution, including async methods and lambdas, and paths from other machines. Frames outside the solution are marked isUserCode=false.")]
    public Task<IReadOnlyList<StackFrameInfo>> ResolveStackTraceAsync(
        [Description("The stack trace text (lines starting with 'at ').")] string stackTrace,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => stackTraces.ResolveAsync(stackTrace, cancellationToken));

    [McpServerTool(Name = "find_unused_symbols", Title = "Find unused code", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Finds declarations (types, methods, properties, fields, events) that nothing in the solution references. By default only non-public symbols, and never overrides, interface implementations, entry points or attributed members (which reflection/frameworks may use).")]
    public Task<IReadOnlyList<SymbolSummary>> FindUnusedSymbolsAsync(
        [Description("Limit to one project (name as in get_workspace_info).")] string? projectName = null,
        [Description("Also report public/protected symbols (risky for libraries).")] bool includePublic = false,
        [Description("Maximum results (default 100).")] int limit = 100,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => analysis.FindUnusedSymbolsAsync(projectName, includePublic, limit, cancellationToken));

    [McpServerTool(Name = "get_complexity_metrics", Title = "Complexity metrics", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Cyclomatic complexity, maximum nesting and line count per method/accessor, most complex first. Use to find code that needs refactoring.")]
    public Task<IReadOnlyList<MemberComplexity>> GetComplexityMetricsAsync(
        [Description("A .cs file to measure.")] string? filePath = null,
        [Description("A project to measure (when no filePath).")] string? projectName = null,
        [Description("Only report members at least this complex (default 5).")] int minimumComplexity = 5,
        [Description("Maximum results (default 50).")] int limit = 50,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, async () => (IReadOnlyList<MemberComplexity>)(await analysis.GetComplexityMetricsAsync(filePath, projectName, minimumComplexity, cancellationToken).ConfigureAwait(false)).Take(Math.Max(1, limit)).ToArray());

    [McpServerTool(Name = "analyze_flow", Title = "Data and control flow", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Data-flow and control-flow analysis of the statements (or the expression) in a line range: variables flowing in (parameters an extracted method needs) and out (values it must return), declared/read/written/captured variables, whether 'this' is used, and jumps (return/break/continue) leaving the selection. Use before extracting or moving code, or to understand a block.")]
    public Task<FlowAnalysis> AnalyzeFlowAsync(
        [Description("Absolute path of the .cs file.")] string filePath,
        [Description("1-based first line of the selection.")] int startLine,
        [Description("1-based last line (default: startLine).")] int? endLine = null,
        [Description("Optional 1-based start column, to select part of a line (e.g. one expression).")] int? startColumn = null,
        [Description("Optional 1-based end column (exclusive).")] int? endColumn = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => flow.AnalyzeAsync(filePath, startLine, endLine ?? startLine, startColumn, endColumn, cancellationToken));

    [McpServerTool(Name = "get_generated_code", Title = "Generated code", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists code produced by source generators ([GeneratedRegex], LoggerMessage, JSON, ...) and implicit global usings. Pass hintName to read one file's text.")]
    public Task<GeneratedDocuments> GetGeneratedCodeAsync(
        [Description("Limit to one project.")] string? projectName = null,
        [Description("File name of one generated document to return in full, e.g. 'RegexGenerator.g.cs'.")] string? hintName = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => analysis.GetGeneratedDocumentsAsync(projectName, hintName, cancellationToken));
}
