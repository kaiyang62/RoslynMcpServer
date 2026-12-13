namespace RoslynMcp.Core.Models;

public sealed record ProjectSummary(
    string Name,
    string FilePath,
    string Style,
    string TargetFramework,
    IReadOnlyList<string> TargetFrameworks,
    string AssemblyName,
    string OutputType,
    int DocumentCount,
    IReadOnlyList<string> ProjectReferences,
    int AssemblyReferenceCount,
    string FrameworkSource,
    bool IsInSolution)
{
    public required string LanguageVersion { get; init; }

    /// <summary>Explicit runtime-async compiler flag, if configured by this project.</summary>
    public string? RuntimeAsync { get; init; }

    /// <summary>Direct PackageReferences ("Id Version").</summary>
    public IReadOnlyList<string> PackageReferences { get; init; } = [];

    /// <summary>File names of the loaded solutions listing this project; empty when it was reached through a reference.</summary>
    public IReadOnlyList<string> Solutions { get; init; } = [];
}

/// <param name="Paths">The loaded solutions/projects.</param>
public sealed record WorkspaceSummary(
    IReadOnlyList<string> Paths,
    IReadOnlyList<ProjectSummary> Projects,
    IReadOnlyList<string> Warnings,
    long LoadMilliseconds);

public sealed record RefreshResult(int Changed, int Added, int Removed, bool Reloaded);

public sealed record DependencyNode(string Project, string? FilePath, string[] Dependencies, string[] Dependents);

public sealed record ProjectDependencies(DependencyNode[] Projects, bool Transitive, IReadOnlyList<string[]> Cycles);
