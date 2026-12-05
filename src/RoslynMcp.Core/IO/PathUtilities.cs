namespace RoslynMcp.Core.IO;

/// <summary>Helpers for paths written in MSBuild files, which may use either separator.</summary>
public static class PathUtilities
{
    /// <summary>Path comparer matching the host OS: case-sensitive on Linux only.</summary>
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    public static StringComparison Comparison { get; } =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>Converts both '\' and '/' to the OS separator.</summary>
    public static string ToOsSeparators(string path) =>
        path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    /// <summary>Converts both '\' and '/' to '/', the form used for glob patterns.</summary>
    public static string ToForwardSlashes(string path) => path.Replace('\\', '/');

    /// <summary>Resolves an MSBuild path (relative or absolute, any separator) to a full OS path.</summary>
    public static string ToFullPath(string baseDirectory, string path)
    {
        var osPath = ToOsSeparators(path.Trim());
        return Path.GetFullPath(Path.IsPathRooted(osPath) ? osPath : Path.Combine(baseDirectory, osPath));
    }

    /// <summary>Walks from <paramref name="startDirectory"/> up to the root looking for <paramref name="fileName"/>.</summary>
    public static string? FindFileUpwards(IFileSystem fileSystem, string startDirectory, string fileName)
    {
        for (var directory = startDirectory; !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            var candidate = Path.Combine(directory, fileName);
            if (fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
