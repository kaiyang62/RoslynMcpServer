using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.ProjectSystem;

/// <summary>
/// Computes a project's Compile items. SDK projects get the implicit <c>**/*.cs</c> glob minus
/// bin/obj and hidden folders; legacy projects use only their explicit items.
/// </summary>
public sealed class SourceFileResolver(IFileSystem fileSystem) : ISourceFileResolver
{
    private const string DefaultInclude = "**/*.cs";

    public IReadOnlyList<string> Resolve(ProjectDefinition project)
    {
        var directory = project.Directory;
        var files = new HashSet<string>(PathUtilities.Comparer);

        if (project.EnableDefaultCompileItems)
        {
            var excludes = DefaultExcludes(project).Select(p => Glob.Create(directory, p)).ToArray();
            AddMatches(files, Glob.Create(directory, DefaultInclude), excludes);
        }

        foreach (var item in project.CompileItems)
        {
            if (item.Kind == CompileItemKind.Include)
            {
                var excludes = item.Exclude is null
                    ? []
                    : item.Exclude.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => Glob.Create(directory, p)).ToArray();
                AddMatches(files, Glob.Create(directory, item.Pattern), excludes);
            }
            else
            {
                var remove = Glob.Create(directory, item.Pattern);
                files.RemoveWhere(remove.IsMatch);
            }
        }

        return files.Order(StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<string> DefaultExcludes(ProjectDefinition project)
    {
        yield return Trimmed(project.GetProperty("BaseOutputPath"), "bin") + "/**";
        yield return Trimmed(project.GetProperty("BaseIntermediateOutputPath"), "obj") + "/**";
        foreach (var extra in (project.GetProperty("DefaultItemExcludes") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            yield return extra;
        }
    }

    private static string Trimmed(string? path, string fallback) =>
        string.IsNullOrWhiteSpace(path) ? fallback : PathUtilities.ToForwardSlashes(path).TrimEnd('/');

    private void AddMatches(HashSet<string> files, Glob include, Glob[] excludes)
    {
        if (!include.HasWildcards)
        {
            if (fileSystem.FileExists(include.LiteralPath) && !excludes.Any(e => e.IsMatch(include.LiteralPath)))
            {
                files.Add(include.LiteralPath);
            }

            return;
        }

        foreach (var file in Walk(include.BaseDirectory, include.Recursive ? int.MaxValue : include.Depth, excludes))
        {
            if (include.IsMatch(file) && !excludes.Any(e => e.IsMatch(file)))
            {
                files.Add(file);
            }
        }
    }

    private IEnumerable<string> Walk(string directory, int remainingDepth, Glob[] excludes)
    {
        foreach (var file in fileSystem.EnumerateFiles(directory))
        {
            yield return file;
        }

        if (remainingDepth <= 0)
        {
            yield break;
        }

        foreach (var child in fileSystem.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(child);
            if (name.StartsWith('.') || excludes.Any(e => e.MatchesWholeDirectory(child)))
            {
                continue;
            }

            foreach (var file in Walk(child, remainingDepth - 1, excludes))
            {
                yield return file;
            }
        }
    }
}
