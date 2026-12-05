using System.Text;

namespace RoslynMcp.Core.IO;

/// <summary><see cref="IFileSystem"/> backed by the real disk.</summary>
public sealed class PhysicalFileSystem : IFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public IEnumerable<string> EnumerateFiles(string directory) =>
        Directory.Exists(directory) ? Directory.EnumerateFiles(directory) : [];

    public void WriteAllText(string path, string content)
    {
        var encoding = HasUtf8Bom(path) ? new UTF8Encoding(encoderShouldEmitUTF8Identifier: true) : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, encoding);
    }

    public void MoveFile(string sourcePath, string destinationPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        File.Move(sourcePath, destinationPath);
    }

    public IEnumerable<string> EnumerateDirectories(string directory) =>
        Directory.Exists(directory) ? Directory.EnumerateDirectories(directory) : [];

    private static bool HasUtf8Bom(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        Span<byte> buffer = stackalloc byte[3];
        using var stream = File.OpenRead(path);
        return stream.Read(buffer) == 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF;
    }
}
