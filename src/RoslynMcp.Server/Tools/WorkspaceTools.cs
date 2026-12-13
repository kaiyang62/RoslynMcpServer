using Microsoft.Extensions.Logging;
using System.ComponentModel;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Server.Tools;

[McpServerToolType]
public sealed class WorkspaceTools(IWorkspaceManager workspace, ILogger<WorkspaceTools> logger)
{
    [McpServerTool(Name = "load_solution", Title = "Load solution", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Loads .sln, .slnx, .slnf or .csproj files (SDK-style or legacy, .NET or .NET Framework) without running MSBuild. Several solutions can be loaded together (separate paths with ';', or use append=true) so references, callers and renames cross solutions. Usually unnecessary: the solutions given at startup, or the one in the working directory, load automatically. Returns projects, the solutions listing them, target frameworks and reference warnings.")]
    public Task<WorkspaceSummary> LoadSolutionAsync(
        [Description("Absolute path of a solution or project file; several separated by ';'.")] string path,
        [Description("Add to the solutions already loaded instead of replacing them.")] bool append = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => append ? workspace.AddAsync(path, cancellationToken) : workspace.LoadAsync(path, cancellationToken));

    [McpServerTool(Name = "get_workspace_info", Title = "Workspace info", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the loaded projects (style, target framework, C# version, explicit runtime-async flag, references, document count) and load warnings such as unresolved references.")]
    public Task<WorkspaceSummary> GetWorkspaceInfoAsync(CancellationToken cancellationToken) =>
        ToolGuard.RunAsync(logger, async () =>
        {
            await workspace.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
            return workspace.Summary!;
        });

    [McpServerTool(Name = "refresh_workspace", Title = "Refresh workspace", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Syncs with files on disk: edited, added and deleted source files, and edited project files. Every query already does this, so call it only to see what changed.")]
    public Task<RefreshResult> RefreshWorkspaceAsync(CancellationToken cancellationToken) =>
        ToolGuard.RunAsync(logger, () => workspace.RefreshAsync(cancellationToken));
}
