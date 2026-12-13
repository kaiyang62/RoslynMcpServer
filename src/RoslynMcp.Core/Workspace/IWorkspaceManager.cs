using RoslynMcp.Core.Models;

namespace RoslynMcp.Core.Workspace;

public interface IWorkspaceManager : ISolutionProvider
{
    WorkspaceSummary? Summary { get; }

    Task<ProjectDependencies> GetProjectDependenciesAsync(string? projectName, bool transitive, CancellationToken cancellationToken);

    /// <summary>Loads one solution or project, or several separated by ';', replacing what is loaded.</summary>
    Task<WorkspaceSummary> LoadAsync(string path, CancellationToken cancellationToken);

    /// <summary>Loads several solutions/projects together, so references and renames cross between them.</summary>
    Task<WorkspaceSummary> LoadAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken);

    /// <summary>Adds a solution or project to those already loaded.</summary>
    Task<WorkspaceSummary> AddAsync(string path, CancellationToken cancellationToken);

    Task<RefreshResult> RefreshAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Marks files as changed so the next query re-reads them even if the file system's timestamp
    /// resolution hides the change. Call after writing files.
    /// </summary>
    Task InvalidateAsync(IEnumerable<string> paths, CancellationToken cancellationToken);
}
