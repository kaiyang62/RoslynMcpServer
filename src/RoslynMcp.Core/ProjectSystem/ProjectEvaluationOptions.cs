namespace RoslynMcp.Core.ProjectSystem;

/// <summary>Settings that MSBuild would normally take from the command line.</summary>
public sealed record ProjectEvaluationOptions
{
    public string Configuration { get; init; } = "Debug";

    /// <summary>Used when a project's target framework cannot be determined.</summary>
    public string FallbackTargetFramework { get; init; } = $"net{Environment.Version.Major}.0";

    /// <summary>
    /// When true (the default), each framework of a multi-targeted project is evaluated as its own inner build
    /// and analysed as its own Roslyn project. When false only the first framework is analysed.
    /// </summary>
    public bool AnalyzeAllTargetFrameworks { get; init; } = true;

    /// <summary>
    /// Folders (e.g. the root of all your repositories) searched for the project that builds a referenced DLL
    /// when the DLL is not next to its project, such as a shared drop/binaries folder. Empty: no search.
    /// </summary>
    public IReadOnlyList<string> ProjectSearchRoots { get; init; } = [];

    /// <summary>Extra global properties, as if passed with <c>-p:Name=Value</c>.</summary>
    public IReadOnlyDictionary<string, string> GlobalProperties { get; init; } = new Dictionary<string, string>();
}
