using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.Tests.Fakes;

/// <summary>A file system that lives entirely in memory, keyed by full path.</summary>
internal sealed class InMemoryFileSystem : IFileSystem
{
    private readonly Dictionary<string, (string Content, DateTime LastWrite)> _files = new(StringComparer.Ordinal);
    private DateTime _clock = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static string Root { get; } = OperatingSystem.IsWindows() ? @"C:\repo" : "/repo";

    /// <summary>Builds a full path under <see cref="Root"/> from a forward-slash relative path.</summary>
    public static string PathOf(string relative) =>
        Path.GetFullPath(Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    public InMemoryFileSystem Add(string relativePath, string content = "")
    {
        _clock = _clock.AddSeconds(1);
        _files[PathOf(relativePath)] = (content, _clock);
        return this;
    }

    public void Delete(string relativePath) => _files.Remove(PathOf(relativePath));

    public string Read(string relativePath) => ReadAllText(PathOf(relativePath));

    public void WriteAllText(string path, string content)
    {
        _clock = _clock.AddSeconds(1);
        _files[Normalize(path)] = (content, _clock);
    }

    public void MoveFile(string sourcePath, string destinationPath)
    {
        var content = ReadAllText(sourcePath);
        _files.Remove(Normalize(sourcePath));
        WriteAllText(destinationPath, content);
    }

    public bool FileExists(string path) => _files.ContainsKey(Normalize(path));

    public bool DirectoryExists(string path)
    {
        var prefix = Normalize(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return _files.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal));
    }

    public string ReadAllText(string path) =>
        _files.TryGetValue(Normalize(path), out var file) ? file.Content : throw new FileNotFoundException(path);

    public DateTime GetLastWriteTimeUtc(string path) =>
        _files.TryGetValue(Normalize(path), out var file) ? file.LastWrite : DateTime.MinValue;

    public IEnumerable<string> EnumerateFiles(string directory)
    {
        var dir = Normalize(directory).TrimEnd(Path.DirectorySeparatorChar);
        return _files.Keys.Where(k => string.Equals(Path.GetDirectoryName(k), dir, StringComparison.Ordinal)).ToArray();
    }

    public IEnumerable<string> EnumerateDirectories(string directory)
    {
        var dir = Normalize(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return _files.Keys
            .Where(k => k.StartsWith(dir, StringComparison.Ordinal))
            .Select(k => k[dir.Length..])
            .Where(rest => rest.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Select(rest => dir + rest[..rest.IndexOf(Path.DirectorySeparatorChar, StringComparison.Ordinal)])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static string Normalize(string path) => Path.GetFullPath(path);
}
