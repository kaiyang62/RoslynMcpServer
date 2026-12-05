using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynMcp.Core.Workspace;

public interface IAnalyzerReferenceProvider
{
    /// <summary>Returns an analyzer reference (whose source generators Roslyn runs), or null if the file is missing.</summary>
    AnalyzerReference? TryGetReference(string analyzerPath);
}
