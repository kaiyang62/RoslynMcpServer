namespace RoslynMcp.Core.ProjectSystem;

public interface IProjectFileReader
{
    /// <summary>Reads and evaluates a .csproj (SDK or legacy style) without invoking MSBuild.</summary>
    ProjectDefinition Read(string projectPath);

    /// <summary>Evaluates one framework of a multi-targeted project, as MSBuild's inner build does (TargetFramework is a global property).</summary>
    ProjectDefinition Read(string projectPath, string targetFramework);

    /// <param name="targetFramework">Evaluate one framework of a multi-targeted project, or null.</param>
    /// <param name="solutionDirectory">The solution's folder, used for <c>$(SolutionDir)</c>; null to use the nearest folder above the project that contains a solution.</param>
    ProjectDefinition Read(string projectPath, string? targetFramework, string? solutionDirectory);
}
