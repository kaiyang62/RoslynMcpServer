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
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => search.SearchAsync(query, kind, limit, cancellationToken));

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
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => navigation.GetSymbolInfoAsync(new SymbolQuery(symbolName, filePath, line, column), cancellationToken));

    [McpServerTool(Name = "get_type_members", Title = "Type members", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists a type's members (constructors, methods, properties, fields, events) with C# signatures, doc summaries and locations. Works for framework and NuGet types, so you can see an API without decompiling. Given a member, uses its containing type.")]
    public Task<TypeMembers> GetTypeMembersAsync(
        [Description(SymbolNameDescription)] string? symbolName = null,
        [Description(FilePathDescription)] string? filePath = null,
        [Description(LineDescription)] int? line = null,
        [Description(ColumnDescription)] int? column = null,
        [Description("Also list members inherited from base classes (except System.Object).")] bool includeInherited = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => navigation.GetTypeMembersAsync(new SymbolQuery(symbolName, filePath, line, column), includeInherited, cancellationToken));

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
