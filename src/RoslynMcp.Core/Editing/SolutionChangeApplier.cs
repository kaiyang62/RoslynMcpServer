using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Editing;

/// <inheritdoc cref="ISolutionChangeApplier"/>
public sealed class SolutionChangeApplier(IWorkspaceManager workspace, IFileSystem fileSystem) : ISolutionChangeApplier
{
    public async Task<EditResult> ApplyAsync(
        Solution original,
        Solution changed,
        string summary,
        EditOptions options,
        IReadOnlyDictionary<string, string>? fileMoves,
        CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var projectChanges = changed.GetChanges(original).GetProjectChanges().ToArray();
        var changedIds = projectChanges.SelectMany(p => p.GetChangedDocuments(onlyGetDocumentsWithTextChanges: true)).ToArray();
        var addedIds = projectChanges.SelectMany(p => p.GetAddedDocuments()).ToArray();
        if (projectChanges.Any(p => p.GetRemovedDocuments().Any()))
        {
            warnings.Add("The change removes documents; files are not deleted automatically.");
        }

        // Merge every project's copy of a file (one per target framework, or linked files) into one text.
        var texts = new Dictionary<string, (SourceText Before, SourceText After, IReadOnlyList<LineChange> Lines)>(PathUtilities.Comparer);
        foreach (var group in changedIds.GroupBy(id => original.GetDocument(id)!.FilePath!, PathUtilities.Comparer))
        {
            var before = await original.GetDocument(group.First())!.GetTextAsync(cancellationToken).ConfigureAwait(false);
            var merged = new List<TextChange>();
            foreach (var id in group)
            {
                // Document-level diffing yields minimal changes even when the texts share no edit history.
                var changes = await changed.GetDocument(id)!.GetTextChangesAsync(original.GetDocument(id)!, cancellationToken).ConfigureAwait(false);
                foreach (var change in changes)
                {
                    if (merged.Any(m => m.Span == change.Span && m.NewText == change.NewText))
                    {
                        continue;
                    }

                    if (merged.Any(m => m.Span.OverlapsWith(change.Span) || (m.Span.IsEmpty && change.Span.IsEmpty && m.Span.Start == change.Span.Start)))
                    {
                        warnings.Add($"{Path.GetFileName(group.Key)}: conflicting edits between frameworks at offset {change.Span.Start}; kept the first.");
                        continue;
                    }

                    merged.Add(change);
                }
            }

            var ordered = merged.OrderBy(c => c.Span.Start).ToArray();
            texts[group.Key] = (before, before.WithChanges(ordered), LineChangeBuilder.Build(before, ordered));
        }

        var added = new Dictionary<string, string>(PathUtilities.Comparer);
        foreach (var id in addedIds)
        {
            var document = changed.GetDocument(id)!;
            var path = document.FilePath ?? Path.Combine(Path.GetDirectoryName(document.Project.FilePath)!, Path.Combine([.. document.Folders, document.Name]));
            added.TryAdd(path, (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString());
        }

        // Check the merged text in every copy of each file: a fix may edit the declaration in one framework's copy
        // and the call sites in another's, which only compiles once merged.
        var verify = changed;
        var verifyIds = new List<DocumentId>(addedIds);
        foreach (var (path, text) in texts)
        {
            foreach (var id in changed.GetDocumentIdsWithFilePath(path))
            {
                verify = verify.WithDocumentText(id, text.After);
                verifyIds.Add(id);
            }
        }

        var newErrors = await FindNewErrorsAsync(original, verify, verifyIds, cancellationToken).ConfigureAwait(false);
        var moves = fileMoves ?? new Dictionary<string, string>();
        var files = texts.Select(t => new FileChange(t.Key, moves.GetValueOrDefault(t.Key), t.Value.Lines))
            .Concat(moves.Keys.Where(k => !texts.ContainsKey(k)).Select(k => new FileChange(k, moves[k], [])))
            .Concat(added.Select(a => new FileChange(a.Key, a.Key, [new LineChange(1, 0, string.Empty, a.Value)])))
            .OrderBy(f => f.FilePath, StringComparer.Ordinal)
            .ToArray();

        if (files.Length == 0)
        {
            return new EditResult(false, summary + " (no changes)", files, newErrors, warnings);
        }

        if (options.Preview)
        {
            return new EditResult(false, "Preview: " + summary, files, newErrors, warnings);
        }

        if (newErrors.Count > 0 && !options.Force)
        {
            warnings.Add("Nothing was written because the change introduces compiler errors. Pass force=true to apply anyway.");
            return new EditResult(false, summary, files, newErrors, warnings);
        }

        var touched = new List<string>();
        foreach (var (path, text) in texts)
        {
            fileSystem.WriteAllText(path, text.After.ToString());
            touched.Add(path);
        }

        foreach (var (path, content) in added)
        {
            fileSystem.WriteAllText(path, content);
            touched.Add(path);
            touched.AddRange(AddExplicitCompileItems(changed, path, warnings));
        }

        foreach (var (from, to) in moves)
        {
            if (fileSystem.FileExists(to))
            {
                warnings.Add($"Did not rename {Path.GetFileName(from)}: {to} already exists.");
                continue;
            }

            fileSystem.MoveFile(from, to);
            touched.AddRange([from, to]);
            touched.AddRange(UpdateExplicitCompileItems(original, from, to));
        }

        await workspace.InvalidateAsync(touched, cancellationToken).ConfigureAwait(false);
        return new EditResult(true, summary, files, newErrors, warnings);
    }

    /// <summary>Legacy projects list every file, so a new file needs a Compile item next to the existing ones.</summary>
    private List<string> AddExplicitCompileItems(Solution solution, string path, List<string> warnings)
    {
        var updated = new List<string>();
        var projectFiles = solution.GetDocumentIdsWithFilePath(path)
            .Select(id => solution.GetProject(id.ProjectId)?.FilePath)
            .OfType<string>()
            .Distinct(PathUtilities.Comparer);
        foreach (var projectFile in projectFiles)
        {
            var content = fileSystem.ReadAllText(projectFile);
            if (Regex.IsMatch(content, "<Project[^>]*\\sSdk\\s*=", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            {
                continue;
            }

            var items = Regex.Matches(content, "^([ \\t]*)<Compile\\s+Include\\s*=\\s*\"([^\"]*)\"[^>]*?(/>|>.*?</Compile>)[ \\t]*\\r?$", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            if (items.Count == 0)
            {
                warnings.Add($"Add {Path.GetFileName(path)} to {Path.GetFileName(projectFile)}: no Compile item was found to place it next to.");
                continue;
            }

            var last = items[^1];
            var separator = last.Groups[2].Value.Contains('/', StringComparison.Ordinal) ? '/' : '\\';
            var relative = Path.GetRelativePath(Path.GetDirectoryName(projectFile)!, path).Replace(Path.DirectorySeparatorChar, separator).Replace(Path.AltDirectorySeparatorChar, separator);
            var newline = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var insertAt = last.Index + last.Value.TrimEnd('\r').Length;
            fileSystem.WriteAllText(projectFile, content.Insert(insertAt, $"{newline}{last.Groups[1].Value}<Compile Include=\"{relative}\" />"));
            updated.Add(projectFile);
        }

        return updated;
    }

    /// <summary>Legacy projects list every file, so a moved file must be renamed in its Compile item.</summary>
    private List<string> UpdateExplicitCompileItems(Solution solution, string from, string to)
    {
        var updated = new List<string>();
        var projectFiles = solution.GetDocumentIdsWithFilePath(from)
            .Select(id => solution.GetProject(id.ProjectId)?.FilePath)
            .OfType<string>()
            .Distinct(PathUtilities.Comparer);
        foreach (var projectFile in projectFiles)
        {
            var directory = Path.GetDirectoryName(projectFile)!;
            var oldRelative = Path.GetRelativePath(directory, from);
            var newRelative = Path.GetRelativePath(directory, to);
            var content = fileSystem.ReadAllText(projectFile);
            var pattern = "(Include\\s*=\\s*\")" + Regex.Escape(oldRelative).Replace("/", "[\\\\/]", StringComparison.Ordinal).Replace("\\\\\\\\", "[\\\\/]", StringComparison.Ordinal) + "\"";
            var replaced = Regex.Replace(content, pattern, m =>
            {
                var original = m.Value[m.Groups[1].Length..^1];
                var separator = original.Contains('\\', StringComparison.Ordinal) ? '\\' : '/';
                return m.Groups[1].Value + newRelative.Replace(Path.DirectorySeparatorChar, separator).Replace(Path.AltDirectorySeparatorChar, separator) + "\"";
            }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            if (!string.Equals(replaced, content, StringComparison.Ordinal))
            {
                fileSystem.WriteAllText(projectFile, replaced);
                updated.Add(projectFile);
            }
        }

        return updated;
    }

    private static async Task<IReadOnlyList<DiagnosticInfo>> FindNewErrorsAsync(Solution original, Solution changed, IEnumerable<DocumentId> ids, CancellationToken cancellationToken)
    {
        var before = new List<string>();
        var after = new List<(Diagnostic Diagnostic, string Project)>();
        foreach (var id in ids.Distinct())
        {
            if (original.GetDocument(id) is { } old && await old.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is { } oldModel)
            {
                before.AddRange(oldModel.GetDiagnostics(cancellationToken: cancellationToken).Where(IsError).Select(Key));
            }

            var document = changed.GetDocument(id)!;
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            after.AddRange(model!.GetDiagnostics(cancellationToken: cancellationToken).Where(IsError).Select(d => (d, document.Project.Name)));
        }

        var remaining = before.GroupBy(k => k, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var introduced = new List<(Diagnostic Diagnostic, string Project)>();
        foreach (var item in after)
        {
            var key = Key(item.Diagnostic);
            if (remaining.TryGetValue(key, out var count) && count > 0)
            {
                remaining[key] = count - 1;
            }
            else
            {
                introduced.Add(item);
            }
        }

        return introduced
            .GroupBy(i => (i.Diagnostic.Id, i.Diagnostic.Location.SourceTree?.FilePath, i.Diagnostic.Location.SourceSpan))
            .Select(g => new DiagnosticInfo(
                g.First().Diagnostic.Id,
                g.First().Diagnostic.Severity.ToString(),
                g.First().Diagnostic.GetMessage(CultureInfo.InvariantCulture),
                SymbolMapper.ToLocation(g.First().Diagnostic.Location, includeLineText: true),
                g.Select(i => i.Project).Distinct(StringComparer.Ordinal).ToArray()))
            .ToArray();

        static bool IsError(Diagnostic d) => d.Severity == DiagnosticSeverity.Error;
        static string Key(Diagnostic d) => d.Id + "|" + d.GetMessage(CultureInfo.InvariantCulture);
    }
}
