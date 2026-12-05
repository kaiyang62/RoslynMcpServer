namespace RoslynMcp.Core.Workspace;

public sealed record WorkspaceManagerOptions
{
    /// <summary>Solutions or projects to load on first use (several separated by ';'), e.g. from the --solution argument.</summary>
    public string? InitialPath { get; init; }

    /// <summary>Searched for a single .slnx/.sln/.csproj when nothing has been loaded explicitly.</summary>
    public string WorkingDirectory { get; init; } = Environment.CurrentDirectory;
}
