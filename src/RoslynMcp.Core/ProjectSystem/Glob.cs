using System.Text;
using System.Text.RegularExpressions;
using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.ProjectSystem;

/// <summary>
/// An MSBuild-style file pattern (<c>**</c>, <c>*</c>, <c>?</c>) anchored at a base directory.
/// </summary>
internal sealed class Glob
{
    private static readonly RegexOptions s_options =
        RegexOptions.CultureInvariant | (OperatingSystem.IsLinux() ? RegexOptions.None : RegexOptions.IgnoreCase);

    private readonly Regex? _regex;
    private readonly Regex? _wholeDirectory;

    private Glob(string baseDirectory, string? wildcardPart, string literalPath)
    {
        BaseDirectory = baseDirectory;
        LiteralPath = literalPath;
        if (wildcardPart is null)
        {
            return;
        }

        var prefix = Regex.Escape(Slashes(baseDirectory).TrimEnd('/'));
        _regex = new Regex("^" + prefix + "/" + ToRegex(wildcardPart) + "$", s_options);
        Recursive = wildcardPart.Contains("**", StringComparison.Ordinal);
        Depth = wildcardPart.Count(c => c == '/');

        if (wildcardPart == "**")
        {
            _wholeDirectory = new Regex("^" + prefix + "$", s_options);
        }
        else if (wildcardPart.EndsWith("/**", StringComparison.Ordinal))
        {
            _wholeDirectory = new Regex("^" + prefix + "/" + ToRegex(wildcardPart[..^3]) + "$", s_options);
        }
    }

    /// <summary>The deepest directory without wildcards; enumeration starts here.</summary>
    public string BaseDirectory { get; }

    /// <summary>For patterns without wildcards, the full path of the single file.</summary>
    public string LiteralPath { get; }

    public bool HasWildcards => _regex is not null;

    public bool Recursive { get; }

    /// <summary>Number of directory levels below <see cref="BaseDirectory"/> for non-recursive patterns.</summary>
    public int Depth { get; }

    public static Glob Create(string projectDirectory, string pattern)
    {
        var segments = PathUtilities.ToForwardSlashes(pattern.Trim()).Split('/');
        var firstWildcard = Array.FindIndex(segments, s => s.Contains('*', StringComparison.Ordinal) || s.Contains('?', StringComparison.Ordinal));
        if (firstWildcard < 0)
        {
            var literal = PathUtilities.ToFullPath(projectDirectory, pattern);
            return new Glob(Path.GetDirectoryName(literal)!, null, literal);
        }

        var literalPart = string.Join('/', segments[..firstWildcard]);
        var baseDirectory = literalPart.Length == 0 && !pattern.StartsWith('/')
            ? Path.GetFullPath(projectDirectory)
            : PathUtilities.ToFullPath(projectDirectory, literalPart.Length == 0 ? "/" : literalPart);
        return new Glob(baseDirectory, string.Join('/', segments[firstWildcard..]), baseDirectory);
    }

    public bool IsMatch(string fullPath) =>
        _regex?.IsMatch(Slashes(fullPath)) ?? PathUtilities.Comparer.Equals(fullPath, LiteralPath);

    /// <summary>True when every file below <paramref name="directory"/> matches (e.g. <c>bin/**</c>).</summary>
    public bool MatchesWholeDirectory(string directory) => _wholeDirectory?.IsMatch(Slashes(directory)) == true;

    private static string Slashes(string path) => path.Replace('\\', '/');

    private static string ToRegex(string pattern)
    {
        var builder = new StringBuilder();
        var segments = pattern.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var last = i == segments.Length - 1;
            if (segment == "**")
            {
                builder.Append(last ? ".*" : "(?:[^/]+/)*");
                continue;
            }

            foreach (var c in segment)
            {
                builder.Append(c switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    _ => Regex.Escape(c.ToString()),
                });
            }

            if (!last)
            {
                builder.Append('/');
            }
        }

        return builder.ToString();
    }
}
