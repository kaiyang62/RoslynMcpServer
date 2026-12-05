using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Editing;

/// <summary>One changed range of lines. Lines are 1-based and refer to the file before the change.</summary>
public sealed record LineChange(int StartLine, int EndLine, string OldText, string NewText);

/// <param name="FilePath">The file that changed (its path before any move).</param>
/// <param name="NewFilePath">Set when the file was renamed or moved, or for a newly created file.</param>
/// <param name="Changes">Changed line ranges; empty for a new file.</param>
public sealed record FileChange(string FilePath, string? NewFilePath, IReadOnlyList<LineChange> Changes);

/// <param name="Applied">True when files were written; false for previews and for edits blocked by new errors.</param>
/// <param name="Summary">One-line description of what was (or would be) done.</param>
/// <param name="Files">Every affected file.</param>
/// <param name="NewErrors">Compiler errors the edit would introduce in the changed files.</param>
/// <param name="Warnings">Anything the agent should know, e.g. why nothing was written.</param>
public sealed record EditResult(
    bool Applied,
    string Summary,
    IReadOnlyList<FileChange> Files,
    IReadOnlyList<DiagnosticInfo> NewErrors,
    IReadOnlyList<string> Warnings);

/// <param name="Preview">Report the changes without writing files.</param>
/// <param name="Force">Write even when the edit introduces compiler errors.</param>
public record EditOptions(bool Preview = false, bool Force = false);

public sealed record RenameOptions(
    bool RenameOverloads = false,
    bool RenameInStrings = false,
    bool RenameInComments = false,
    bool RenameFile = true,
    bool Preview = false,
    bool Force = false)
{
    public EditOptions ToEditOptions() => new(Preview, Force);
}

/// <summary>An edit request that cannot be carried out; the message says why.</summary>
public sealed class EditRejectedException : RoslynMcpException
{
    public EditRejectedException()
    {
    }

    public EditRejectedException(string message)
        : base(message)
    {
    }

    public EditRejectedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
