namespace RoslynMcp.Core.ProjectSystem;

public interface ISourceFileResolver
{
    /// <summary>Lists the C# files a project compiles, in a stable order.</summary>
    IReadOnlyList<string> Resolve(ProjectDefinition project);
}
