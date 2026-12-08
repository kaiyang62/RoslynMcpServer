namespace RoslynMcp.Core.ProjectSystem;

public enum ProjectStyle
{
    /// <summary>SDK-style project (<c>&lt;Project Sdk="..."&gt;</c>) with implicit globbing.</summary>
    Sdk,

    /// <summary>Classic non-SDK project with explicit <c>Compile</c> items.</summary>
    Legacy,
}

public enum CompileItemKind
{
    Include,
    Remove,
}

/// <summary>A <c>Compile</c> include/remove; <see cref="Pattern"/> uses forward slashes and may contain globs.</summary>
public sealed record CompileItem(CompileItemKind Kind, string Pattern, string? Exclude = null);

/// <summary>A <c>Reference</c> item. <see cref="HintPath"/> is a full path, or null for framework/GAC references.</summary>
public sealed record AssemblyReference(string Name, string? HintPath);

public sealed record PackageReference(string Id, string? Version);

public sealed record UsingDirective(string Namespace, string? Alias = null, bool IsStatic = false);

/// <summary>
/// Everything this tool needs from a project file, evaluated without MSBuild.
/// </summary>
public sealed record ProjectDefinition
{
    public required string FilePath { get; init; }

    public required ProjectStyle Style { get; init; }

    public string? Sdk { get; init; }

    public required string AssemblyName { get; init; }

    public required IReadOnlyList<TargetFramework> TargetFrameworks { get; init; }

    public string OutputType { get; init; } = "Library";

    public string? LangVersion { get; init; }

    public string? Nullable { get; init; }

    public bool AllowUnsafeBlocks { get; init; }

    public IReadOnlyList<string> DefineConstants { get; init; } = [];

    public bool ImplicitUsings { get; init; }

    public IReadOnlyList<UsingDirective> Usings { get; init; } = [];

    public bool EnableDefaultCompileItems { get; init; }

    public IReadOnlyList<CompileItem> CompileItems { get; init; } = [];

    public IReadOnlyList<string> ProjectReferences { get; init; } = [];

    public IReadOnlyList<AssemblyReference> AssemblyReferences { get; init; } = [];

    public IReadOnlyList<PackageReference> PackageReferences { get; init; } = [];

    public IReadOnlyList<string> FrameworkReferences { get; init; } = [];

    /// <summary>Assemblies named by InternalsVisibleTo items (the SDK turns them into attributes).</summary>
    public IReadOnlyList<string> InternalsVisibleTo { get; init; } = [];

    /// <summary>AdditionalFiles items (full paths), which analyzers read.</summary>
    public IReadOnlyList<string> AdditionalFiles { get; init; } = [];

    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();

    public string Name => Path.GetFileNameWithoutExtension(FilePath);

    public string Directory => Path.GetDirectoryName(FilePath)!;

    /// <summary>The framework used for analysis: the first one when the project multi-targets.</summary>
    public TargetFramework TargetFramework => TargetFrameworks[0];

    public bool NullableEnabled => string.Equals(Nullable, "enable", StringComparison.OrdinalIgnoreCase);

    public string? GetProperty(string name) => Properties.TryGetValue(name, out var value) ? value : null;
}
