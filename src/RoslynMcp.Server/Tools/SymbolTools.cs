using Microsoft.Extensions.Logging;
using System.ComponentModel;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Server.Tools;

[McpServerToolType]
public sealed class SymbolTools(ISymbolSearchService search, ISymbolNavigationService navigation, ILogger<SymbolTools> logger)
{
    internal const string SymbolNameDescription = "Symbol to look up: simple name ('OrderService'), qualified ('Shop.OrderService.Place'), with parameter types ('Place(int, string)'), or a documentation ID ('M:Shop.OrderService.Place(System.Int32)'). Alternatively give filePath and line.";
    internal const string FilePathDescription = "Absolute path of a source file, used with line to identify a symbol by position.";
    internal const string LineDescription = "1-based line number. Without column, the symbol named by symbolName on that line is used, else the first declaration on it.";
    internal const string ColumnDescription = "Optional 1-based column of the symbol on the line.";

    [McpServerTool(Name = "search_symbols", Title = "Search symbols", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Finds type and member declarations by name across the solution. Matches substrings and camel-case humps ('OrdSvc' finds 'OrderService'). Use instead of grep to locate a class, method or property; returns file and line.")]
    public Task<IReadOnlyList<SymbolSummary>> SearchSymbolsAsync(
        [Description("Name or part of a name.")] string query,
        [Description("Optional kind filter: class, interface, struct, record, union, enum, delegate, method, property, field, event, constructor, type (any type) or member (any member).")] string? kind = null,
        [Description("Maximum results (default 30).")] int limit = 30,
        [Description("Skip this many matches.")] int offset = 0,
        [Description("compact omits extra metadata, normal keeps it, full adds declaration lines.")] string detailLevel = "normal",
        [Description("Override inclusion of declaration lines.")] bool? includeSource = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => search.SearchAsync(query, kind, new SymbolOutput(detailLevel, null, includeSource, limit, offset), cancellationToken));

    [McpServerTool(Name = "go_to_definition", Title = "Go to definition", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns where a symbol is declared (all parts of partial types). Identify the symbol by name, or by the position of a usage (filePath + line [+ column]).")]
    public Task<IReadOnlyList<SymbolSummary>> GoToDefinitionAsync(
        [Description(SymbolNameDescription)] string? symbolName = null,
        [Description(FilePathDescription)] string? filePath = null,
        [Description(LineDescription)] int? line = null,
        [Description(ColumnDescription)] int? column = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => navigation.GetDefinitionsAsync(new SymbolQuery(symbolName, filePath, line, column), cancellationToken));

    [McpServerTool(Name = "get_symbol_info", Title = "Symbol info", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns a symbol's kind, signature, accessibility, modifiers, type, base types/interfaces, union case types, XML doc summary and declaration locations. Works for framework and NuGet symbols too.")]
    public Task<IReadOnlyList<SymbolDetails>> GetSymbolInfoAsync(
        [Description(SymbolNameDescription)] string? symbolName = null,
        [Description(FilePathDescription)] string? filePath = null,
        [Description(LineDescription)] int? line = null,
        [Description(ColumnDescription)] int? column = null,
        [Description("compact omits docs and extra metadata, normal includes docs, full also includes source.")] string detailLevel = "normal",
        [Description("Override documentation inclusion.")] bool? includeDocumentation = null,
        [Description("Override source inclusion.")] bool? includeSource = null,
        [Description("Maximum matches per symbol.")] int limit = 25,
        [Description("Skip this many matches per symbol.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => navigation.GetSymbolInfoAsync(new SymbolQuery(symbolName, filePath, line, column), new SymbolOutput(detailLevel, includeDocumentation, includeSource, limit, offset), cancellationToken));

    [McpServerTool(Name = "batch_query", Title = "Batch symbol info", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Looks up 1–50 symbol names on one snapshot. Returns get_symbol_info matches or an error per name in input order. Use compact for a quick overview.")]
    public Task<IReadOnlyList<BatchSymbolResult>> BatchQueryAsync(
        [Description("Symbol names, qualified signatures or documentation IDs.")] string[] symbols,
        [Description("compact omits docs and extra metadata, normal includes docs, full also includes source.")] string detailLevel = "normal",
        [Description("Override documentation inclusion.")] bool? includeDocumentation = null,
        [Description("Override source inclusion.")] bool? includeSource = null,
        [Description("Maximum matches per symbol.")] int limit = 25,
        [Description("Skip this many matches per symbol.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => navigation.BatchQueryAsync(symbols, new SymbolOutput(detailLevel, includeDocumentation, includeSource, limit, offset), cancellationToken));

    [McpServerTool(Name = "get_type_members", Title = "Type members", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists a type's members (constructors, methods, properties, fields, events) with C# signatures, doc summaries and locations. Works for framework and NuGet types, so you can see an API without decompiling. Given a member, uses its containing type.")]
    public Task<TypeMembers> GetTypeMembersAsync(
        [Description(SymbolNameDescription)] string? symbolName = null,
        [Description(FilePathDescription)] string? filePath = null,
        [Description(LineDescription)] int? line = null,
        [Description(ColumnDescription)] int? column = null,
        [Description("Also list members inherited from base classes (except System.Object).")] bool includeInherited = false,
        [Description("compact omits docs and source lines, normal includes docs, full also includes source.")] string detailLevel = "normal",
        [Description("Override documentation inclusion.")] bool? includeDocumentation = null,
        [Description("Override source line inclusion.")] bool? includeSource = null,
        [Description("Maximum members.")] int? limit = null,
        [Description("Skip this many members.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => navigation.GetTypeMembersAsync(new SymbolQuery(symbolName, filePath, line, column), includeInherited,
            new SymbolOutput(detailLevel, includeDocumentation, includeSource, limit ?? int.MaxValue, offset), cancellationToken));

    [McpServerTool(Name = "get_symbol_source", Title = "Symbol source", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns the source code of just one declaration (a method, property, class...) with its line range, so you do not have to read the whole file.")]
    public Task<IReadOnlyList<SymbolSource>> GetSymbolSourceAsync(
        [Description(SymbolNameDescription)] string? symbolName = null,
        [Description(FilePathDescription)] string? filePath = null,
        [Description(LineDescription)] int? line = null,
        [Description(ColumnDescription)] int? column = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => navigation.GetSymbolSourceAsync(new SymbolQuery(symbolName, filePath, line, column), cancellationToken));
}
