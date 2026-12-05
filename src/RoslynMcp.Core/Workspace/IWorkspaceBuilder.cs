using Microsoft.CodeAnalysis;
using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;

namespace RoslynMcp.Core.Workspace;

/// <summary>
/// One Roslyn project: a whole project, or one framework of a multi-targeted project.
/// <see cref="Project"/> is that build; <see cref="Owner"/> is the project it belongs to.
/// </summary>
public sealed record ProjectState(ProjectId Id, LoadedProject Project, ResolvedReferences References, string? GeneratedUsingsPath)
{
    public LoadedProject Owner { get; init; } = Project;
}

/// <summary>A Roslyn solution built from a project graph.</summary>
public sealed record BuiltWorkspace(Solution Solution, IReadOnlyList<ProjectState> Projects, IReadOnlyList<string> Warnings);

public interface IWorkspaceBuilder
{
    BuiltWorkspace Build(ProjectGraph graph, CancellationToken cancellationToken);

    /// <summary>Creates a document for a source file that appeared after loading.</summary>
    DocumentInfo CreateDocument(ProjectId projectId, string projectDirectory, string filePath);
}
