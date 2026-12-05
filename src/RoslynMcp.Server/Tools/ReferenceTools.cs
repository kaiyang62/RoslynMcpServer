using Microsoft.Extensions.Logging;
using System.ComponentModel;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Server.Tools;

[McpServerToolType]
public sealed class ReferenceTools(IReferenceService references, ILogger<ReferenceTools> logger)
{
    [McpServerTool(Name = "find_references", Title = "Find references", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Finds every semantic reference to a symbol across all projects, including legacy projects that reference others by DLL. Unlike grep it ignores comments, strings and same-named symbols. Returns file, line and line text.")]
    public Task<IReadOnlyList<SymbolReferences>> FindReferencesAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("Maximum references returned per symbol (default 100); totalCount always gives the full count.")] int limit = 100,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => references.FindReferencesAsync(new SymbolQuery(symbolName, filePath, line, column), limit, cancellationToken));

    [McpServerTool(Name = "find_implementations", Title = "Find implementations", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("For an interface: implementing types. For a class: derived classes. For an interface/abstract/virtual member: implementations and overrides.")]
    public Task<IReadOnlyList<SymbolSummary>> FindImplementationsAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => references.FindImplementationsAsync(new SymbolQuery(symbolName, filePath, line, column), cancellationToken));

    [McpServerTool(Name = "find_callers", Title = "Find callers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the methods/properties that call a member, with call sites. isDirect=false means the caller invokes an override or implementation rather than the member itself.")]
    public Task<IReadOnlyList<CallerInfo>> FindCallersAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("Maximum callers returned (default 50).")] int limit = 50,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => references.FindCallersAsync(new SymbolQuery(symbolName, filePath, line, column), limit, cancellationToken));

    [McpServerTool(Name = "get_type_hierarchy", Title = "Type hierarchy", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Shows a type's base classes, all implemented interfaces and all derived types across the solution. Given a member, uses its containing type.")]
    public Task<TypeHierarchy> GetTypeHierarchyAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => references.GetTypeHierarchyAsync(new SymbolQuery(symbolName, filePath, line, column), cancellationToken));
}
