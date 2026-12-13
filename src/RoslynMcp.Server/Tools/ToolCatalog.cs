using RoslynMcp.Server.Hosting;

namespace RoslynMcp.Server.Tools;

/// <summary>Which tool classes the server exposes.</summary>
public static class ToolCatalog
{
    public static IReadOnlyList<Type> ReadOnlyTools { get; } =
        [typeof(WorkspaceTools), typeof(SymbolTools), typeof(ReferenceTools), typeof(DocumentTools), typeof(AnalysisTools), typeof(PlanningTools)];

    public static IReadOnlyList<Type> EditingTools { get; } = [typeof(EditTools)];

    public static IReadOnlyList<Type> For(RoslynMcpOptions options) =>
        options.ReadOnly ? ReadOnlyTools : [.. ReadOnlyTools, .. EditingTools];
}
