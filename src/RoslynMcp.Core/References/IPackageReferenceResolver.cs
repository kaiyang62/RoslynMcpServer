using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

public sealed record PackageAssemblies(IReadOnlyList<string> AssemblyPaths, IReadOnlyList<string> Warnings)
{
    /// <summary>C# source generators and analyzers shipped in the packages.</summary>
    public IReadOnlyList<string> AnalyzerPaths { get; init; } = [];
}

public interface IPackageReferenceResolver
{
    PackageAssemblies Resolve(ProjectDefinition project);
}
