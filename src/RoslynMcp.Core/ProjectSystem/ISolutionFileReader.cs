namespace RoslynMcp.Core.ProjectSystem;

public interface ISolutionFileReader
{
    /// <summary>Returns the full paths of the C# projects listed in a .sln, .slnx or .slnf file.</summary>
    IReadOnlyList<string> ReadProjectPaths(string solutionPath);
}
