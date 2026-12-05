namespace RoslynMcp.Server.Hosting;

/// <summary>
/// Server settings, read from command-line arguments (<c>--solution path</c>) or environment
/// variables prefixed with <c>ROSLYN_MCP_</c> (<c>ROSLYN_MCP_SOLUTION</c>).
/// </summary>
public sealed class RoslynMcpOptions
{
    /// <summary>Solutions or projects to load on first use, several separated by ';'. When empty, the working directory is searched.</summary>
    public string? Solution { get; set; }

    /// <summary>Build configuration used to evaluate conditions such as <c>'$(Configuration)' == 'Debug'</c>.</summary>
    public string Configuration { get; set; } = "Debug";

    /// <summary>Analyse every framework of multi-targeted projects (default), or only the first one for speed.</summary>
    public bool AllTargetFrameworks { get; set; } = true;

    /// <summary>
    /// Folders, separated by ';', searched for the project that builds a referenced DLL when the DLL is not next to
    /// its project (shared drop folders, other repositories). Typically the folder containing all your repositories.
    /// </summary>
    public string? SearchRoots { get; set; }

    /// <summary>When true, the tools that modify files (rename, code actions, formatting) are not offered.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Folder for the error log (exceptions only). Defaults to the per-user application-data folder.</summary>
    public string? LogDirectory { get; set; }

    /// <summary>Directory searched for a solution when none is given. Defaults to the current directory.</summary>
    public string? WorkingDirectory { get; set; }
}
