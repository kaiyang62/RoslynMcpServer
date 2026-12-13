using System.Diagnostics;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Services;

namespace RoslynMcp.Core.Workspace;

/// <summary>
/// Owns the loaded solution. Every <see cref="GetSolutionAsync"/> call first syncs with the disk:
/// edited files get new text, new and deleted files are added and removed, and an edited project
/// file triggers a reload. Only timestamps are checked, so this is cheap.
/// </summary>
public sealed class WorkspaceManager(
    IProjectGraphLoader graphLoader,
    IWorkspaceBuilder workspaceBuilder,
    ISourceFileResolver sourceResolver,
    IFileSystem fileSystem,
    WorkspaceManagerOptions options) : IWorkspaceManager, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private LoadedState? _state;

    public WorkspaceSummary? Summary => _state?.Summary;

    public Task<WorkspaceSummary> LoadAsync(string path, CancellationToken cancellationToken) => LoadAsync(SplitPaths(path), cancellationToken);

    public async Task<WorkspaceSummary> LoadAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _state = Load(paths, cancellationToken);
            return _state.Summary;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<WorkspaceSummary> AddAsync(string path, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Startup solutions load lazily: if nothing is loaded yet, append to them rather than replace them.
            var current = _state?.Paths ?? TryDiscover();
            var paths = current.Concat(SplitPaths(path)).Select(p => Path.GetFullPath(p, options.WorkingDirectory)).Distinct(PathUtilities.Comparer).ToArray();
            _state = Load(paths, cancellationToken);
            return _state.Summary;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Solution> GetSolutionAsync(CancellationToken cancellationToken) =>
        (await GetSnapshotAsync(cancellationToken).ConfigureAwait(false)).Solution;

    public async Task<ProjectDependencies> GetProjectDependenciesAsync(string? projectName, bool transitive, CancellationToken cancellationToken)
    {
        var (solution, cycles) = await GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var graph = solution.GetProjectDependencyGraph();
        var projects = string.IsNullOrWhiteSpace(projectName) ? solution.Projects : DocumentService.FindProjects(solution, projectName);
        string[] Names(IEnumerable<ProjectId> ids) => ids.Select(id => solution.GetProject(id)!.Name).Order(StringComparer.Ordinal).ToArray();
        var nodes = projects.OrderBy(p => p.Name, StringComparer.Ordinal).Select(p =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new DependencyNode(p.Name, p.FilePath,
                Names(transitive ? graph.GetProjectsThatThisProjectTransitivelyDependsOn(p.Id) : graph.GetProjectsThatThisProjectDirectlyDependsOn(p.Id)),
                Names(transitive ? graph.GetProjectsThatTransitivelyDependOnThisProject(p.Id) : graph.GetProjectsThatDirectlyDependOnThisProject(p.Id)));
        }).ToArray();
        return new ProjectDependencies(nodes, transitive, cycles);
    }

    private async Task<(Solution Solution, IReadOnlyList<string[]> Cycles)> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_state is null)
            {
                _state = Load(Discover(), cancellationToken);
            }
            else
            {
                Refresh(cancellationToken);
            }

            return (_state.Solution, _state.Cycles);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _state is null ? throw new WorkspaceNotLoadedException() : Refresh(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task InvalidateAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var set = paths.Select(Path.GetFullPath).ToHashSet(PathUtilities.Comparer);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_state is null)
            {
                return;
            }

            foreach (var id in _state.DocumentStamps.Keys.ToArray())
            {
                if (_state.Solution.GetDocument(id)?.FilePath is { } path && set.Contains(path))
                {
                    _state.DocumentStamps[id] = DateTime.MinValue;
                }
            }

            foreach (var project in _state.ProjectStamps.Keys.Where(set.Contains).ToArray())
            {
                _state.ProjectStamps[project] = DateTime.MinValue;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private LoadedState Load(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var graph = graphLoader.Load(paths.Select(p => Path.GetFullPath(p, options.WorkingDirectory)).ToArray());
        var built = workspaceBuilder.Build(graph, cancellationToken);

        var documentStamps = new Dictionary<DocumentId, DateTime>();
        foreach (var state in built.Projects)
        {
            foreach (var document in built.Solution.GetProject(state.Id)!.Documents.Where(d => d.FilePath != state.GeneratedUsingsPath))
            {
                documentStamps[document.Id] = fileSystem.GetLastWriteTimeUtc(document.FilePath!);
            }
        }

        var projectStamps = built.Projects
            .Select(p => p.Project.Definition.FilePath)
            .Distinct(PathUtilities.Comparer)
            .ToDictionary(p => p, fileSystem.GetLastWriteTimeUtc, PathUtilities.Comparer);
        var summary = Summarize(graph.RootPaths, built, stopwatch.ElapsedMilliseconds);
        return new LoadedState(graph.RootPaths, built, projectStamps, documentStamps, summary, graph.Cycles) { Solution = built.Solution };
    }

    private RefreshResult Refresh(CancellationToken cancellationToken)
    {
        var state = _state!;
        if (state.ProjectStamps.Any(p => fileSystem.GetLastWriteTimeUtc(p.Key) != p.Value))
        {
            _state = Load(state.Paths, cancellationToken);
            return new RefreshResult(0, 0, 0, Reloaded: true);
        }

        var solution = state.Solution;
        int changed = 0, added = 0, removed = 0;
        foreach (var projectState in state.Built.Projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var definition = projectState.Project.Definition;
            var onDisk = sourceResolver.Resolve(definition).ToHashSet(PathUtilities.Comparer);
            var project = solution.GetProject(projectState.Id)!;

            foreach (var document in project.Documents.Where(d => d.FilePath != projectState.GeneratedUsingsPath).ToArray())
            {
                if (!onDisk.Remove(document.FilePath!))
                {
                    solution = solution.RemoveDocument(document.Id);
                    state.DocumentStamps.Remove(document.Id);
                    removed++;
                    continue;
                }

                var stamp = fileSystem.GetLastWriteTimeUtc(document.FilePath!);
                if (state.DocumentStamps.TryGetValue(document.Id, out var known) && known == stamp)
                {
                    continue;
                }

                solution = solution.WithDocumentText(document.Id, SourceText.From(fileSystem.ReadAllText(document.FilePath!), Encoding.UTF8));
                state.DocumentStamps[document.Id] = stamp;
                changed++;
            }

            foreach (var newFile in onDisk)
            {
                var info = workspaceBuilder.CreateDocument(projectState.Id, definition.Directory, newFile);
                solution = solution.AddDocument(info);
                state.DocumentStamps[info.Id] = fileSystem.GetLastWriteTimeUtc(newFile);
                added++;
            }
        }

        state.Solution = solution;
        return new RefreshResult(changed, added, removed, Reloaded: false);
    }

    /// <summary>"a.sln;b.sln" lists several solutions.</summary>
    private static string[] SplitPaths(string paths) =>
        paths.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private string[] TryDiscover()
    {
        try
        {
            return Discover();
        }
        catch (WorkspaceNotLoadedException)
        {
            return [];
        }
    }

    private string[] Discover()
    {
        if (options.InitialPath is { Length: > 0 } initial)
        {
            return SplitPaths(initial).Select(p => Path.GetFullPath(p, options.WorkingDirectory)).ToArray();
        }

        var files = fileSystem.EnumerateFiles(options.WorkingDirectory).ToArray();
        foreach (var extension in new[] { ".slnx", ".sln", ".csproj" })
        {
            var matches = files.Where(f => f.EndsWith(extension, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length == 1)
            {
                return [matches[0]];
            }

            if (matches.Length > 1)
            {
                throw new WorkspaceNotLoadedException($"Several {extension} files are in {options.WorkingDirectory}; call load_solution with one of: {string.Join(", ", matches.Select(Path.GetFileName))}");
            }
        }

        throw new WorkspaceNotLoadedException();
    }

    private static WorkspaceSummary Summarize(IReadOnlyList<string> paths, BuiltWorkspace built, long milliseconds)
    {
        var solution = built.Solution;
        var projects = built.Projects.Select(p =>
        {
            var definition = p.Project.Definition;
            var roslynProject = solution.GetProject(p.Id)!;
            var options = (CSharpParseOptions)roslynProject.ParseOptions!;
            return new ProjectSummary(
                roslynProject.Name,
                definition.FilePath,
                definition.Style.ToString(),
                definition.TargetFramework.Moniker,
                p.Owner.Definition.TargetFrameworks.Select(t => t.Moniker).ToArray(),
                definition.AssemblyName,
                definition.OutputType,
                roslynProject.DocumentIds.Count,
                roslynProject.ProjectReferences.Select(r => solution.GetProject(r.ProjectId)!.Name).ToArray(),
                p.References.AssemblyPaths.Count,
                p.References.FrameworkSource,
                p.Project.IsInSolution)
            {
                LanguageVersion = options.LanguageVersion.ToDisplayString(),
                RuntimeAsync = options.Features.GetValueOrDefault("runtime-async"),
                PackageReferences = definition.PackageReferences.Select(r => r.Version is null ? r.Id : $"{r.Id} {r.Version}").ToArray(),
                Solutions = p.Owner.Solutions.Select(Path.GetFileName).OfType<string>().ToArray(),
            };
        }).ToArray();
        return new WorkspaceSummary(paths, projects, built.Warnings, milliseconds);
    }

    private sealed record LoadedState(
        IReadOnlyList<string> Paths,
        BuiltWorkspace Built,
        Dictionary<string, DateTime> ProjectStamps,
        Dictionary<DocumentId, DateTime> DocumentStamps,
        WorkspaceSummary Summary,
        IReadOnlyList<string[]> Cycles)
    {
        public required Solution Solution { get; set; }
    }
}
