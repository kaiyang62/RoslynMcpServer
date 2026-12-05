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
public sealed class EditTools(IRenameService rename, ICodeActionService codeActions, IFormattingService formatting, ILogger<EditTools> logger)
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
    [Description("Lists Roslyn's light-bulb actions at a position or selection: fixes for diagnostics there (add using, implement interface, generate member, ...) and refactorings (extract method/local, inline, convert, introduce parameter, use expression body, ...). Apply one with apply_code_action.")]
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
