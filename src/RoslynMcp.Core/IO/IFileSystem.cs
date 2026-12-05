namespace RoslynMcp.Core.IO;

/// <summary>
/// The file-system operations the project system needs. Abstracted so every parser and resolver
/// can be unit tested in memory.
/// </summary>
public interface IFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    string ReadAllText(string path);

    DateTime GetLastWriteTimeUtc(string path);

    /// <summary>Files directly inside <paramref name="directory"/> (not recursive).</summary>
    IEnumerable<string> EnumerateFiles(string directory);

    /// <summary>Writes a file, keeping the byte-order mark of the file it replaces.</summary>
    void WriteAllText(string path, string content);

    void MoveFile(string sourcePath, string destinationPath);

    /// <summary>Directories directly inside <paramref name="directory"/> (not recursive).</summary>
    IEnumerable<string> EnumerateDirectories(string directory);
}
