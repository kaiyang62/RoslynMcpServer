namespace RoslynMcp.Core.ProjectSystem;

public interface IProjectGraphLoader
{
    /// <summary>Loads a .sln, .slnx, .slnf or .csproj and every project it reaches.</summary>
    ProjectGraph Load(string path);

    /// <summary>Loads several solutions/projects into one graph; a project shared by several is loaded once.</summary>
    ProjectGraph Load(IReadOnlyList<string> paths);
}
