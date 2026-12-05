using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>
/// Generators that ship enabled in a package or pack but that MSBuild targets remove unless the project
/// opts in. Both emit interceptors, so when enabled their namespace must be allowed for interceptors too.
/// </summary>
public static class OptInGenerators
{
    private static readonly Gate[] s_gates =
    [
        new("Microsoft.Extensions.Configuration.Binder.SourceGeneration.dll", "EnableConfigurationBindingGenerator", "Microsoft.Extensions.Configuration.Binder.SourceGeneration"),
        new("Microsoft.AspNetCore.Http.RequestDelegateGenerator.dll", "EnableRequestDelegateGenerator", "Microsoft.AspNetCore.Http.Generated"),
    ];

    /// <summary>False for an opt-in generator the project has not enabled.</summary>
    public static bool IsAllowed(string analyzerPath, ProjectDefinition project)
    {
        var fileName = Path.GetFileName(analyzerPath);
        var gate = s_gates.FirstOrDefault(g => g.AssemblyFileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        return gate is null || IsEnabled(gate, project);
    }

    /// <summary>Namespaces allowed to contain interceptors: the project's own list plus those of enabled generators.</summary>
    public static IReadOnlyList<string> InterceptorNamespaces(ProjectDefinition project) =>
        $"{project.GetProperty("InterceptorsNamespaces")};{project.GetProperty("InterceptorsPreviewNamespaces")}"
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(ns => !ns.StartsWith("$(", StringComparison.Ordinal))
            .Concat(s_gates.Where(g => IsEnabled(g, project)).Select(g => g.InterceptorsNamespace))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static bool IsEnabled(Gate gate, ProjectDefinition project) =>
        IsTrue(project.GetProperty(gate.EnablingProperty)) || IsTrue(project.GetProperty("PublishAot"));

    private static bool IsTrue(string? value) => string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private sealed record Gate(string AssemblyFileName, string EnablingProperty, string InterceptorsNamespace);
}
