using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>
/// Last resort: the running runtime's own assemblies. Navigation works, but some APIs of the
/// project's real framework may be missing, so results are flagged as a fallback.
/// </summary>
public sealed class RuntimeFallbackFrameworkProvider : IFrameworkReferenceProvider
{
    private static readonly Lazy<string[]> s_runtimeAssemblies = new(LoadRuntimeAssemblies);

    public FrameworkReferences? TryResolve(ProjectDefinition project) =>
        new(s_runtimeAssemblies.Value, "running .NET runtime " + Environment.Version, IsFallback: true);

    private static string[] LoadRuntimeAssemblies()
    {
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var trusted = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)?.Split(Path.PathSeparator) ?? [];
        return trusted
            .Where(p => string.Equals(Path.GetDirectoryName(p), runtimeDirectory, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
