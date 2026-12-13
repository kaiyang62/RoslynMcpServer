using Microsoft.Extensions.Logging;
using System.ComponentModel;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Server.Tools;

[McpServerToolType]
public sealed class ReferenceTools(IReferenceService references, ICallGraphService callGraph, ILogger<ReferenceTools> logger)
{
    [McpServerTool(Name = "find_references", Title = "Find references", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Finds every semantic reference to a symbol across all projects, including legacy projects that reference others by DLL. Unlike grep it ignores comments, strings and same-named symbols. Each reference has file, line, line text and a kind: read, write, readwrite, invocation, methodgroup, creation, type, inheritance, attribute, nameof, using, documentation (kindCounts summarises them). Filter with kinds, e.g. [\"write\"] to find every assignment of a field or property.")]
    public Task<IReadOnlyList<SymbolReferences>> FindReferencesAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("Maximum references returned per symbol (default 100); totalCount always gives the full count.")] int limit = 100,
        [Description("Only these kinds of reference, e.g. [\"write\", \"readwrite\"] or [\"invocation\"].")] string[]? kinds = null,
        [Description("Skip this many references after filtering by kind.")] int offset = 0,
        [Description("Include the referenced source lines.")] bool includeSource = true,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => references.FindReferencesAsync(new SymbolQuery(symbolName, filePath, line, column), limit, kinds, cancellationToken, offset, includeSource));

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

    [McpServerTool(Name = "get_call_graph", Title = "Call graph", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Multi-hop call tree of a method/property. outgoing: what it calls, then what those call, in source order, continuing from interface/abstract calls into their implementations (follows dependency injection). incoming: who calls it, then their callers, including callers that go through an interface or base member it implements. Each node has its declaration and the call site line.")]
    public Task<IReadOnlyList<CallGraph>> GetCallGraphAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("outgoing (default: callees) or incoming (callers).")] string direction = "outgoing",
        [Description("Hops to follow, 1-10 (default 3).")] int depth = 3,
        [Description("Outgoing: also list calls into framework/NuGet code (default false).")] bool includeExternal = false,
        [Description("Maximum nodes in the tree (default 150).")] int maxNodes = 150,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => callGraph.GetCallGraphAsync(new SymbolQuery(symbolName, filePath, line, column), new CallGraphRequest(direction, depth, includeExternal, maxNodes), cancellationToken));

    [McpServerTool(Name = "get_type_hierarchy", Title = "Type hierarchy", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Shows base classes, implemented interfaces and all derived types across the solution. For closed types, also reports direct descendants and whether the compiler knows the complete set. Given a member, uses its containing type.")]
    public Task<TypeHierarchy> GetTypeHierarchyAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => references.GetTypeHierarchyAsync(new SymbolQuery(symbolName, filePath, line, column), cancellationToken));
}
