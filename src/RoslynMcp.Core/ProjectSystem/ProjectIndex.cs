using System.Xml.Linq;
using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.ProjectSystem;

/// <summary>
/// Indexes every .csproj under <see cref="ProjectEvaluationOptions.ProjectSearchRoots"/> by assembly name, built
/// lazily on first use. bin, obj, packages, node_modules and hidden folders are skipped.
/// </summary>
public sealed class ProjectIndex(IFileSystem fileSystem, IProjectFileReader reader, ProjectEvaluationOptions options) : IProjectIndex
{
    private static readonly HashSet<string> s_skippedFolders = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "packages", "node_modules" };

    private readonly Lazy<Dictionary<string, List<string>>> _byAssemblyName = new(() => Build(fileSystem, reader, options.ProjectSearchRoots));

    public ProjectIndexMatch? Find(string assemblyName, string nearPath)
    {
        if (options.ProjectSearchRoots.Count == 0 || !_byAssemblyName.Value.TryGetValue(assemblyName, out var candidates))
        {
            return null;
        }

        var best = candidates
            .OrderByDescending(c => PathProximity.CommonPrefixLength(c, nearPath))
            .ThenBy(c => c, StringComparer.Ordinal)
            .First();
        return new ProjectIndexMatch(best, candidates);
    }

    private static Dictionary<string, List<string>> Build(IFileSystem fileSystem, IProjectFileReader reader, IReadOnlyList<string> roots)
    {
        var index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(PathUtilities.Comparer);
        var pending = new Stack<string>(roots.Select(r => Path.GetFullPath(r)));
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var project in fileSystem.EnumerateFiles(directory).Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
            {
                if (seen.Add(project) && AssemblyNameOf(fileSystem, reader, project) is { } name)
                {
                    if (!index.TryGetValue(name, out var list))
                    {
                        index[name] = list = [];
                    }

                    list.Add(project);
                }
            }

            foreach (var child in fileSystem.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(child);
                if (!name.StartsWith('.') && !s_skippedFolders.Contains(name))
                {
                    pending.Push(child);
                }
            }
        }

        return index;
    }

    /// <summary>Reads a literal AssemblyName cheaply; only evaluates the project when it is computed from properties.</summary>
    private static string? AssemblyNameOf(IFileSystem fileSystem, IProjectFileReader reader, string projectPath)
    {
        try
        {
            var literal = XDocument.Parse(fileSystem.ReadAllText(projectPath)).Descendants().FirstOrDefault(e => e.Name.LocalName == "AssemblyName")?.Value.Trim();
            if (string.IsNullOrEmpty(literal))
            {
                return Path.GetFileNameWithoutExtension(projectPath);
            }

            return literal.Contains("$(", StringComparison.Ordinal) ? reader.Read(projectPath).AssemblyName : literal;
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or InvalidDataException)
        {
            return null;
        }
    }
}

internal static class PathProximity
{
    /// <summary>Length of the shared leading path, in folders; higher means closer.</summary>
    public static int CommonPrefixLength(string a, string b)
    {
        var left = Path.GetFullPath(a).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var right = Path.GetFullPath(b).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var count = 0;
        while (count < left.Length && count < right.Length && PathUtilities.Comparer.Equals(left[count], right[count]))
        {
            count++;
        }

        return count;
    }
}
