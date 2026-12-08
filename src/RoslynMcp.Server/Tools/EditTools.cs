using Microsoft.Extensions.Logging;
using System.ComponentModel;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Server.Tools;

/// <summary>
/// Tools that modify source files. Each one checks that it does not introduce compiler errors (unless forced),
/// supports preview, and returns the changed lines.
/// </summary>
[McpServerToolType]
public sealed class EditTools(
    IRenameService rename,
    ICodeActionService codeActions,
    IFixAllService fixAll,
    IChangeSignatureService changeSignature,
    IExtractInterfaceService extractInterface,
    IFormattingService formatting,
    ILogger<EditTools> logger)
{
    private const string PreviewDescription = "Only report the changes; write nothing.";
    private const string ForceDescription = "Write even if the change introduces compiler errors (they are reported either way).";
    private const string PositionFileDescription = "Absolute path of the .cs file.";
    private const string PositionLineDescription = "1-based line. Without column the whole line is used.";
    private const string PositionColumnDescription = "1-based column of the position or selection start.";
    private const string EndLineDescription = "For a selection (e.g. Extract method): 1-based last line.";
    private const string EndColumnDescription = "For a selection: 1-based column where it ends (exclusive); defaults to end of line.";

    [McpServerTool(Name = "rename_symbol", Title = "Rename symbol", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Semantic rename across the whole solution: declaration, all references, overrides and interface implementations, in every target framework. Renames the file of a type named like its file (and updates legacy .csproj Compile items). Refuses if the result would not compile, unless force=true.")]
    public Task<EditResult> RenameSymbolAsync(
        [Description("New name (a valid C# identifier).")] string newName,
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("Rename all overloads of a method.")] bool renameOverloads = false,
        [Description("Also rename the name inside string literals.")] bool renameInStrings = false,
        [Description("Also rename the name inside comments.")] bool renameInComments = false,
        [Description("Rename Foo.cs when renaming type Foo (default true).")] bool renameFile = true,
        [Description(PreviewDescription)] bool preview = false,
        [Description(ForceDescription)] bool force = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => rename.RenameAsync(
            new SymbolQuery(symbolName, filePath, line, column),
            newName,
            new RenameOptions(renameOverloads, renameInStrings, renameInComments, renameFile, preview, force),
            cancellationToken));

    [McpServerTool(Name = "get_code_actions", Title = "List code actions", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists Roslyn's light-bulb actions at a position or selection: fixes for compiler and analyzer (CA/IDE/package) diagnostics there (add using, implement interface, generate member, make static, ...) and refactorings (extract method/local, inline, convert, introduce parameter, use expression body, ...). Apply one with apply_code_action.")]
    public Task<IReadOnlyList<CodeActionInfo>> GetCodeActionsAsync(
        [Description(PositionFileDescription)] string filePath,
        [Description(PositionLineDescription)] int line,
        [Description(PositionColumnDescription)] int? column = null,
        [Description(EndLineDescription)] int? endLine = null,
        [Description(EndColumnDescription)] int? endColumn = null,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => codeActions.GetCodeActionsAsync(new CodeActionRequest(filePath, line, column, endLine, endColumn), cancellationToken));

    [McpServerTool(Name = "apply_code_action", Title = "Apply code action", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Applies one action listed by get_code_actions (same position/selection, exact title) and writes the result. Refuses if it would introduce compiler errors, unless force=true.")]
    public Task<EditResult> ApplyCodeActionAsync(
        [Description("Title exactly as returned by get_code_actions.")] string title,
        [Description(PositionFileDescription)] string filePath,
        [Description(PositionLineDescription)] int line,
        [Description(PositionColumnDescription)] int? column = null,
        [Description(EndLineDescription)] int? endLine = null,
        [Description(EndColumnDescription)] int? endColumn = null,
        [Description(PreviewDescription)] bool preview = false,
        [Description(ForceDescription)] bool force = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => codeActions.ApplyCodeActionAsync(new CodeActionRequest(filePath, line, column, endLine, endColumn), title, new EditOptions(preview, force), cancellationToken));

    [McpServerTool(Name = "fix_all", Title = "Fix all occurrences", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Fixes every occurrence of one diagnostic (compiler CSxxxx, analyzer CAxxxx, code style IDExxxx, or a package analyzer's ID) in a file, project or the whole solution with Roslyn's 'Fix all', e.g. CS8019/IDE0005 unused usings, CA1822 make static, IDE0161 file-scoped namespaces. Refuses if it would introduce compiler errors, unless force=true.")]
    public Task<EditResult> FixAllAsync(
        [Description("Diagnostic ID, e.g. 'CA1822' (see get_diagnostics with includeAnalyzers/includeCodeStyle).")] string diagnosticId,
        [Description("document (default), project or solution.")] string scope = "document",
        [Description("The file (document scope) or any file of the project (project scope).")] string? filePath = null,
        [Description("The project for project scope (name as in get_workspace_info).")] string? projectName = null,
        [Description("Which fix to use when several are offered (title as in get_code_actions); default the first.")] string? title = null,
        [Description(PreviewDescription)] bool preview = false,
        [Description(ForceDescription)] bool force = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => fixAll.FixAllAsync(new FixAllRequest(diagnosticId, scope, filePath, projectName, title), new EditOptions(preview, force), cancellationToken));

    [McpServerTool(Name = "change_signature", Title = "Change signature", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Reorders, removes and adds parameters of a method or constructor everywhere: its declaration, the interface/base declarations and every implementation/override linked to it, and all call sites (positional and named arguments, extension-method calls, constructor initializers, attributes). List the complete new parameter list in order: keep a parameter with {\"name\": \"x\"}; leave one out to remove it; add one with {\"name\": \"ct\", \"type\": \"CancellationToken\", \"callSiteValue\": \"default\"} or with a defaultValue (existing calls then omit it). Refuses if the result would not compile, unless force=true.")]
    public Task<EditResult> ChangeSignatureAsync(
        [Description("The new parameter list, in order. Each item: name (existing or new), and for new parameters type plus callSiteValue and/or defaultValue.")] SignatureParameter[] parameters,
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description(PreviewDescription)] bool preview = false,
        [Description(ForceDescription)] bool force = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => changeSignature.ChangeSignatureAsync(new SymbolQuery(symbolName, filePath, line, column), parameters, new EditOptions(preview, force), cancellationToken));

    [McpServerTool(Name = "extract_interface", Title = "Extract interface", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Creates an interface from a class's or struct's public instance members (methods, properties, indexers, events, with their XML docs and generic constraints), makes the type implement it, and writes it to I<Name>.cs next to the type (adding a Compile item in legacy projects), or above the type with sameFile=true.")]
    public Task<EditResult> ExtractInterfaceAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("Interface name (default 'I' + type name).")] string? interfaceName = null,
        [Description("Names of the members to include (default: all public instance members).")] string[]? members = null,
        [Description("Declare the interface in the same file, above the type.")] bool sameFile = false,
        [Description(PreviewDescription)] bool preview = false,
        [Description(ForceDescription)] bool force = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => extractInterface.ExtractInterfaceAsync(new SymbolQuery(symbolName, filePath, line, column), new ExtractInterfaceRequest(interfaceName, members, sameFile), new EditOptions(preview, force), cancellationToken));

    [McpServerTool(Name = "format_document", Title = "Format document", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Formats a C# file with Roslyn's formatter, following the repository's .editorconfig.")]
    public Task<EditResult> FormatDocumentAsync(
        [Description(PositionFileDescription)] string filePath,
        [Description(PreviewDescription)] bool preview = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => formatting.FormatDocumentAsync(filePath, new EditOptions(preview), cancellationToken));

    [McpServerTool(Name = "organize_usings", Title = "Organize usings", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Removes unnecessary using directives (only those unused under every target framework, and those already covered by global usings) and sorts the rest.")]
    public Task<EditResult> OrganizeUsingsAsync(
        [Description(PositionFileDescription)] string filePath,
        [Description("Remove unnecessary usings (default true); false only sorts.")] bool removeUnused = true,
        [Description(PreviewDescription)] bool preview = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => formatting.OrganizeUsingsAsync(filePath, removeUnused, new EditOptions(preview), cancellationToken));
}
