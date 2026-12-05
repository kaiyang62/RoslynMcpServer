using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.ProjectSystem;

/// <summary>Reads classic (.sln), XML (.slnx) and filtered (.slnf) solution files.</summary>
public sealed partial class SolutionFileReader(IFileSystem fileSystem) : ISolutionFileReader
{
    public static bool IsSolutionFile(string path) =>
        Path.GetExtension(path).ToUpperInvariant() is ".SLN" or ".SLNX" or ".SLNF";

    public IReadOnlyList<string> ReadProjectPaths(string solutionPath)
    {
        var fullPath = Path.GetFullPath(solutionPath);
        var directory = Path.GetDirectoryName(fullPath)!;
        var content = fileSystem.ReadAllText(fullPath);

        IEnumerable<string> relativePaths = Path.GetExtension(fullPath).ToUpperInvariant() switch
        {
            ".SLNX" => ReadXml(content),
            ".SLNF" => ReadFilter(content, ref directory),
            _ => ReadClassic(content),
        };

        var baseDirectory = directory;
        return relativePaths
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(p => PathUtilities.ToFullPath(baseDirectory, p))
            .Distinct(PathUtilities.Comparer)
            .ToArray();
    }

    private static IEnumerable<string> ReadClassic(string content) =>
        ClassicProjectRegex().Matches(content).Select(m => m.Groups["path"].Value);

    private static IEnumerable<string> ReadXml(string content) =>
        XDocument.Parse(content).Descendants()
            .Where(e => e.Name.LocalName == "Project")
            .Select(e => (string?)e.Attribute("Path"))
            .OfType<string>();

    private static string[] ReadFilter(string content, ref string directory)
    {
        using var json = JsonDocument.Parse(content);
        var solution = json.RootElement.GetProperty("solution");
        var solutionPath = solution.GetProperty("path").GetString() ?? string.Empty;
        directory = Path.GetDirectoryName(PathUtilities.ToFullPath(directory, solutionPath))!;
        return solution.GetProperty("projects").EnumerateArray().Select(p => p.GetString()).OfType<string>().ToArray();
    }

    [GeneratedRegex(@"^\s*Project\(""\{[^}]+\}""\)\s*=\s*""[^""]*""\s*,\s*""(?<path>[^""]+)""", RegexOptions.Multiline)]
    private static partial Regex ClassicProjectRegex();
}
