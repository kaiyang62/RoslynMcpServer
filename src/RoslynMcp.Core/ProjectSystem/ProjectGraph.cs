namespace RoslynMcp.Core.ProjectSystem;

/// <summary>A project plus its references after DLL-to-project mapping.</summary>
/// <param name="Definition">The evaluated project file.</param>
/// <param name="ProjectReferences">Full paths of referenced projects, including DLL references that map to a loaded project.</param>
/// <param name="AssemblyReferences">Assembly references that did not map to a loaded project.</param>
/// <param name="IsInSolution">False when the project was pulled in by a reference rather than listed in the solution.</param>
public sealed record LoadedProject(
    ProjectDefinition Definition,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<AssemblyReference> AssemblyReferences,
    bool IsInSolution)
{
    /// <summary>
    /// For a multi-targeted project, one entry per framework, each evaluated with that framework (its own
    /// defines and references). Empty for single-target projects.
    /// </summary>
    public IReadOnlyList<LoadedProject> InnerBuilds { get; init; } = [];

    /// <summary>Full paths of the loaded solutions that list this project; empty when it was reached through a reference.</summary>
    public IReadOnlyList<string> Solutions { get; init; } = [];

    /// <summary>What to compile: the inner builds, or the project itself when it has a single framework.</summary>
    public IReadOnlyList<LoadedProject> Builds => InnerBuilds.Count > 0 ? InnerBuilds : [this];
}

/// <summary>All projects reachable from one or more solutions, ordered so dependencies come first.</summary>
public sealed record ProjectGraph(IReadOnlyList<string> RootPaths, IReadOnlyList<LoadedProject> Projects, IReadOnlyList<string> Warnings)
{
    public IReadOnlyList<string[]> Cycles { get; init; } = [];
}
