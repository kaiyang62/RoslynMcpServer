using Microsoft.CodeAnalysis;
using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.Services;

public sealed class DocumentNotFoundException : RoslynMcpException
{
    public DocumentNotFoundException()
    {
    }

    public DocumentNotFoundException(string message)
        : base(message)
    {
    }

    public DocumentNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

internal static class DocumentLocator
{
    /// <summary>Finds a document by path, tolerating case differences on case-insensitive systems.</summary>
    public static Document? Find(Solution solution, string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var id = solution.GetDocumentIdsWithFilePath(fullPath).FirstOrDefault();
        if (id is not null)
        {
            return solution.GetDocument(id);
        }

        return solution.Projects
            .SelectMany(p => p.Documents)
            .FirstOrDefault(d => d.FilePath is not null && PathUtilities.Comparer.Equals(d.FilePath, fullPath));
    }

    /// <summary>
    /// Every document for a path: a file of a multi-targeted project is in one project per framework,
    /// and linked files appear in several projects.
    /// </summary>
    public static IReadOnlyList<Document> FindAll(Solution solution, string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var ids = solution.GetDocumentIdsWithFilePath(fullPath);
        if (ids.Length > 0)
        {
            return ids.Select(solution.GetDocument).OfType<Document>().ToArray();
        }

        return solution.Projects
            .SelectMany(p => p.Documents)
            .Where(d => d.FilePath is not null && PathUtilities.Comparer.Equals(d.FilePath, fullPath))
            .ToArray();
    }

    public static IReadOnlyList<Document> GetAll(Solution solution, string filePath)
    {
        var documents = FindAll(solution, filePath);
        return documents.Count > 0 ? documents : [Get(solution, filePath)];
    }

    public static Document Get(Solution solution, string filePath) =>
        Find(solution, filePath) ?? throw new DocumentNotFoundException(
            $"'{filePath}' is not part of the loaded solution. Check the path, or call load_solution / refresh_workspace.");
}
