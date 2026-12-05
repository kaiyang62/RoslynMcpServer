using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.ProjectSystem;

/// <inheritdoc />
public sealed class OutputAssemblyProjectLocator(IFileSystem fileSystem, IProjectFileReader reader) : IOutputAssemblyProjectLocator
{
    /// <summary>bin/Debug/net48/X.dll is three levels below the project folder; allow one more for platform folders.</summary>
    private const int MaxLevels = 4;

    public string? Locate(string assemblyName, string hintPath)
    {
        var directory = Path.GetDirectoryName(hintPath);
        for (var level = 0; level < MaxLevels && !string.IsNullOrEmpty(directory); level++, directory = Path.GetDirectoryName(directory))
        {
            var projects = fileSystem.EnumerateFiles(directory)
                .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (projects.Length == 0)
            {
                continue;
            }

            return projects.FirstOrDefault(p => string.Equals(Path.GetFileNameWithoutExtension(p), assemblyName, StringComparison.OrdinalIgnoreCase))
                ?? projects.FirstOrDefault(p => ProducesAssembly(p, assemblyName));
        }

        return null;
    }

    private bool ProducesAssembly(string projectPath, string assemblyName)
    {
        try
        {
            return string.Equals(reader.Read(projectPath).AssemblyName, assemblyName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException)
        {
            return false;
        }
    }
}
