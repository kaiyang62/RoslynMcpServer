using Microsoft.CodeAnalysis;

namespace RoslynMcp.Core.Workspace;

/// <summary>Gives query services an up-to-date solution snapshot.</summary>
public interface ISolutionProvider
{
    Task<Solution> GetSolutionAsync(CancellationToken cancellationToken);
}
