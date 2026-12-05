namespace RoslynMcp.Core.ProjectSystem;

/// <param name="ProjectPath">The chosen project.</param>
/// <param name="Candidates">Every project producing that assembly; more than one means the choice was ambiguous.</param>
public sealed record ProjectIndexMatch(string ProjectPath, IReadOnlyList<string> Candidates);

/// <summary>Finds, among the projects under the configured search roots, the one that produces an assembly.</summary>
public interface IProjectIndex
{
    /// <param name="nearPath">A path the result should preferably be close to (the HintPath or the referencing project).</param>
    ProjectIndexMatch? Find(string assemblyName, string nearPath);
}
