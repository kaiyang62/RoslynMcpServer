using System.ComponentModel;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Server.Tools;

[McpServerToolType]
public sealed class PlanningTools(IImpactService impact, IChangeValidationService validation, ISemanticContextService context,
    IWorkspaceManager workspace, ILogger<PlanningTools> logger)
{
    [McpServerTool(Name = "analyze_impact", Title = "Analyze change impact", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Estimates risk from static dependencies. Reports affected files, projects, contracts, implementations, related test count and shortest inbound paths. Callers include non-call uses. Use validate_changes to confirm actual diagnostic changes.")]
    public Task<IReadOnlyList<ChangeImpact>> AnalyzeImpactAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("Risk scenario: general, delete, rename, signature, parameters, returnType, accessibility, async or baseType.")] string changeKind = "general",
        [Description("Maximum inbound reference hops (1–10).")] int depth = 3,
        [Description("Maximum members visited per target (1–1000).")] int maxNodes = 150,
        [Description("Maximum results per target.")] int limit = 50,
        [Description("Skip this many results per target.")] int offset = 0,
        [Description("Include referencing source lines.")] bool includeSource = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => impact.AnalyzeAsync(new SymbolQuery(symbolName, filePath, line, column), changeKind,
            new ImpactRequest(depth, maxNodes, limit, offset, includeSource), cancellationToken));

    [McpServerTool(Name = "find_tests", Title = "Find related tests", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Finds xUnit, NUnit and MSTest methods via static references, with shortest paths and suggested dotnet test --filter expressions. Does not measure runtime coverage or execute tests.")]
    public Task<IReadOnlyList<TestMatches>> FindTestsAsync(
        [Description(SymbolTools.SymbolNameDescription)] string? symbolName = null,
        [Description(SymbolTools.FilePathDescription)] string? filePath = null,
        [Description(SymbolTools.LineDescription)] int? line = null,
        [Description(SymbolTools.ColumnDescription)] int? column = null,
        [Description("Follow helper methods and indirect references.")] bool includeIndirect = true,
        [Description("Maximum inbound reference hops (1–10).")] int depth = 3,
        [Description("Maximum members visited per target (1–1000).")] int maxNodes = 150,
        [Description("Maximum results per target.")] int limit = 50,
        [Description("Skip this many results per target.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => impact.FindTestsAsync(new SymbolQuery(symbolName, filePath, line, column),
            new ImpactRequest(includeIndirect ? depth : 1, maxNodes, limit, offset), cancellationToken));

    [McpServerTool(Name = "validate_changes", Title = "Validate proposed changes", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Checks full replacements for existing loaded C# files together on a temporary solution snapshot. Returns introduced and resolved warnings/errors. Valid means no new errors. Never writes files.")]
    public Task<ChangeValidation> ValidateChangesAsync(
        [Description("Each entry contains an absolute filePath and the complete proposed newText.")] ProposedChange[] changes,
        [Description("Also check transitively dependent projects.")] bool includeAffectedProjects = true,
        [Description("Run project analyzers in both snapshots.")] bool includeAnalyzers = false,
        [Description("Maximum entries in each diagnostic list.")] int limit = 100,
        [Description("Skip this many diagnostics in each list.")] int offset = 0,
        [Description("Include source lines in diagnostic locations.")] bool includeSource = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => validation.ValidateAsync(changes, includeAffectedProjects, includeAnalyzers, limit, offset, includeSource, cancellationToken));

    [McpServerTool(Name = "get_semantic_context", Title = "Inspect semantic context", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Reports scope, enclosing type and member, generic constraints, async context, expression type, converted type, nullable flow and operation at a position for each loaded target framework.")]
    public Task<IReadOnlyList<SemanticContext>> GetSemanticContextAsync(
        [Description(SymbolTools.FilePathDescription)] string filePath,
        [Description("1-based source line.")] int line,
        [Description("1-based column on the expression.")] int column,
        [Description("Look up extension methods for the expression's type.")] bool includeExtensions = false,
        [Description("Maximum visible symbols per project.")] int limit = 50,
        [Description("Skip this many visible symbols per project.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => context.GetAsync(filePath, line, column, includeExtensions, limit, offset, cancellationToken));

    [McpServerTool(Name = "get_project_dependencies", Title = "Project dependencies", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists loaded project dependencies and reverse dependencies by framework, including mapped DLL references. Cycles show workspace-wide project file paths before cycle-breaking.")]
    public Task<ProjectDependencies> GetProjectDependenciesAsync(
        [Description("Project name or .csproj path. Omit for all projects.")] string? projectName = null,
        [Description("Include indirect dependencies and dependents.")] bool transitive = false,
        CancellationToken cancellationToken = default) =>
        ToolGuard.RunAsync(logger, () => workspace.GetProjectDependenciesAsync(projectName, transitive, cancellationToken));
}
