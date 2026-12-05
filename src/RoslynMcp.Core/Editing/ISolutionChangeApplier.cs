using Microsoft.CodeAnalysis;

namespace RoslynMcp.Core.Editing;

public interface ISolutionChangeApplier
{
    /// <summary>
    /// Writes the differences between <paramref name="original"/> and <paramref name="changed"/> to disk.
    /// Copies of one file in several projects (frameworks, linked files) are merged. Nothing is written for a
    /// preview, or when the change introduces compiler errors and <see cref="EditOptions.Force"/> is false.
    /// </summary>
    /// <param name="fileMoves">Files to rename after writing (old full path to new full path).</param>
    Task<EditResult> ApplyAsync(
        Solution original,
        Solution changed,
        string summary,
        EditOptions options,
        IReadOnlyDictionary<string, string>? fileMoves,
        CancellationToken cancellationToken);
}
