namespace RoslynMcp.Core.ProjectSystem;

/// <summary>
/// Finds the project that builds a DLL referenced by <c>HintPath</c>, e.g. <c>..\Lib\bin\Debug\Lib.dll</c>
/// comes from <c>..\Lib\Lib.csproj</c>. Lets legacy solutions that reference build outputs instead of
/// projects still navigate into source.
/// </summary>
public interface IOutputAssemblyProjectLocator
{
    string? Locate(string assemblyName, string hintPath);
}
