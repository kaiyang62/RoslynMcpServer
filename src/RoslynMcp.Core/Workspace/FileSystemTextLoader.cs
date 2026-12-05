using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.Workspace;

/// <summary>Loads document text lazily through <see cref="IFileSystem"/>.</summary>
internal sealed class FileSystemTextLoader(IFileSystem fileSystem, string path) : TextLoader
{
    public override Task<TextAndVersion> LoadTextAndVersionAsync(LoadTextOptions options, CancellationToken cancellationToken)
    {
        var text = SourceText.From(fileSystem.ReadAllText(path), Encoding.UTF8, options.ChecksumAlgorithm);
        return Task.FromResult(TextAndVersion.Create(text, VersionStamp.Create(fileSystem.GetLastWriteTimeUtc(path)), path));
    }
}
