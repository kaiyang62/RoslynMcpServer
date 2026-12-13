using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.ProjectSystem;

/// <summary>
/// Builds the project graph: reads the solution, follows ProjectReferences, maps DLL references
/// (with or without HintPath) onto projects that produce them, and orders projects topologically.
/// </summary>
public sealed class ProjectGraphLoader(
    IFileSystem fileSystem,
    ISolutionFileReader solutionReader,
    IProjectFileReader projectReader,
    IOutputAssemblyProjectLocator outputLocator,
    IProjectIndex projectIndex,
    ProjectEvaluationOptions options) : IProjectGraphLoader
{
    public static ProjectGraphLoader Create(IFileSystem fileSystem, ProjectEvaluationOptions options)
    {
        var reader = new ProjectFileReader(fileSystem, options);
        return new ProjectGraphLoader(
            fileSystem,
            new SolutionFileReader(fileSystem),
            reader,
            new OutputAssemblyProjectLocator(fileSystem, reader),
            new ProjectIndex(fileSystem, reader, options),
            options);
    }

    public ProjectGraph Load(string path) => Load([path]);

    public ProjectGraph Load(IReadOnlyList<string> paths)
    {
        var rootPaths = paths.Select(p => Path.GetFullPath(p)).Distinct(PathUtilities.Comparer).ToArray();
        var state = new LoadState();
        foreach (var rootPath in rootPaths)
        {
            if (!fileSystem.FileExists(rootPath))
            {
                throw new FileNotFoundException($"'{rootPath}' does not exist.", rootPath);
            }

            var isSolution = SolutionFileReader.IsSolutionFile(rootPath);
            foreach (var project in isSolution ? solutionReader.ReadProjectPaths(rootPath) : [rootPath])
            {
                if (!state.SolutionsByProject.TryGetValue(project, out var solutions))
                {
                    state.SolutionsByProject[project] = solutions = [];
                }

                solutions.Add(isSolution ? rootPath : project);
            }
        }

        foreach (var project in state.SolutionsByProject.Keys.ToArray())
        {
            LoadClosure(project, state);
        }

        DiscoverReferencedProjects(state);
        var linked = state.Definitions.Values.Select(d => LinkWithInnerBuilds(d, state)).ToList();
        var cycles = new List<string[]>();
        return new ProjectGraph(rootPaths, SortTopologically(linked, state.Warnings, cycles), state.Warnings) { Cycles = cycles };
    }

    private void LoadClosure(string projectPath, LoadState state)
    {
        var pending = new Stack<string>([projectPath]);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (state.Definitions.ContainsKey(current) || !state.Attempted.Add(current))
            {
                continue;
            }

            if (!fileSystem.FileExists(current))
            {
                state.Warnings.Add($"Project file not found: {current}");
                continue;
            }

            try
            {
                // $(SolutionDir) is the folder of the solution listing the project, else the nearest one above it.
                var solutionDirectory = state.SolutionsByProject.TryGetValue(current, out var solutions)
                    && solutions.FirstOrDefault(SolutionFileReader.IsSolutionFile) is { } solution
                    ? Path.GetDirectoryName(solution)
                    : null;
                var definition = projectReader.Read(current, null, solutionDirectory);
                state.Definitions[current] = definition;
                if (!state.ByAssemblyName.TryGetValue(definition.AssemblyName, out var producers))
                {
                    state.ByAssemblyName[definition.AssemblyName] = producers = [];
                }

                producers.Add(definition);
                var inner = options.AnalyzeAllTargetFrameworks && definition.Style == ProjectStyle.Sdk && definition.TargetFrameworks.Count > 1
                    ? definition.TargetFrameworks.Select(t => projectReader.Read(current, t.Moniker, solutionDirectory)).ToArray()
                    : [];
                state.InnerBuilds[current] = inner;
                foreach (var reference in definition.ProjectReferences.Concat(inner.SelectMany(i => i.ProjectReferences)))
                {
                    pending.Push(reference);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException)
            {
                state.Warnings.Add($"Could not read project {current}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Loads the projects behind DLL references: first the project next to the HintPath (..\Lib\bin\Debug\Lib.dll),
    /// then, for DLLs elsewhere (shared drop folders, other repositories), the project index over the search roots.
    /// </summary>
    private void DiscoverReferencedProjects(LoadState state)
    {
        var toScan = state.Definitions.Values.ToList();
        while (toScan.Count > 0)
        {
            var before = state.Definitions.Keys.ToHashSet(PathUtilities.Comparer);
            foreach (var definition in toScan)
            {
                foreach (var reference in definition.AssemblyReferences.Concat(state.InnerBuilds[definition.FilePath].SelectMany(i => i.AssemblyReferences)))
                {
                    var located = reference.HintPath is null ? null : outputLocator.Locate(reference.Name, reference.HintPath);
                    if (located is not null)
                    {
                        LoadClosure(located, state);
                        continue;
                    }

                    if (FindProducer(reference, definition.FilePath, state) is not null
                        || projectIndex.Find(reference.Name, reference.HintPath ?? definition.FilePath) is not { } match)
                    {
                        continue;
                    }

                    if (match.Candidates.Count > 1 && state.ReportedAmbiguities.Add(reference.Name))
                    {
                        state.Warnings.Add($"Assembly '{reference.Name}' is built by several projects under the search roots ({string.Join(", ", match.Candidates)}); using {match.ProjectPath}.");
                    }

                    LoadClosure(match.ProjectPath, state);
                }
            }

            toScan = state.Definitions.Where(kv => !before.Contains(kv.Key)).Select(kv => kv.Value).ToList();
        }
    }

    private static LoadedProject LinkWithInnerBuilds(ProjectDefinition definition, LoadState state)
    {
        var outer = Link(definition, state);
        var inner = state.InnerBuilds[definition.FilePath].Select(i => Link(i, state)).ToArray();
        return inner.Length == 0
            ? outer
            : outer with
            {
                ProjectReferences = inner.SelectMany(i => i.ProjectReferences).Distinct(PathUtilities.Comparer).ToArray(),
                InnerBuilds = inner,
            };
    }

    private static LoadedProject Link(ProjectDefinition definition, LoadState state)
    {
        var projectReferences = definition.ProjectReferences.Where(state.Definitions.ContainsKey).ToList();
        var assemblyReferences = new List<AssemblyReference>();
        foreach (var reference in definition.AssemblyReferences)
        {
            var producer = FindProducer(reference, definition.FilePath, state);
            if (producer is not null && !PathUtilities.Comparer.Equals(producer.FilePath, definition.FilePath))
            {
                if (!projectReferences.Contains(producer.FilePath, PathUtilities.Comparer))
                {
                    projectReferences.Add(producer.FilePath);
                }
            }
            else
            {
                assemblyReferences.Add(reference);
            }
        }

        var solutions = state.SolutionsByProject.TryGetValue(definition.FilePath, out var listed) ? listed.Where(SolutionFileReader.IsSolutionFile).ToArray() : [];
        return new LoadedProject(definition, projectReferences, assemblyReferences, state.SolutionsByProject.ContainsKey(definition.FilePath)) { Solutions = solutions };
    }

    /// <summary>The loaded project building this assembly; with several candidates, the one nearest the DLL (or the referencing project).</summary>
    private static ProjectDefinition? FindProducer(AssemblyReference reference, string referencingProject, LoadState state)
    {
        var candidates = state.ByAssemblyName.GetValueOrDefault(reference.Name)
            ?? (reference.HintPath is null ? null : state.ByAssemblyName.GetValueOrDefault(Path.GetFileNameWithoutExtension(reference.HintPath)));
        if (candidates is null || candidates.Count == 0)
        {
            return null;
        }

        var near = reference.HintPath ?? referencingProject;
        return candidates.OrderByDescending(c => PathProximity.CommonPrefixLength(c.FilePath, near)).ThenBy(c => c.FilePath, StringComparer.Ordinal).First();
    }

    private static List<LoadedProject> SortTopologically(List<LoadedProject> projects, List<string> warnings, List<string[]> cycles)
    {
        var byPath = projects.ToDictionary(p => p.Definition.FilePath, PathUtilities.Comparer);
        var ordered = new List<LoadedProject>();
        var visited = new HashSet<string>(PathUtilities.Comparer);
        var inProgress = new Dictionary<string, int>(PathUtilities.Comparer);
        var stack = new List<string>();

        void Visit(LoadedProject project)
        {
            var path = project.Definition.FilePath;
            if (!visited.Add(path))
            {
                return;
            }

            inProgress.Add(path, stack.Count);
            stack.Add(path);
            var kept = new List<string>();
            foreach (var reference in project.ProjectReferences)
            {
                if (inProgress.TryGetValue(reference, out var start))
                {
                    cycles.Add([.. stack.Skip(start), reference]);
                    warnings.Add($"Project reference cycle detected: {project.Definition.Name} -> {Path.GetFileNameWithoutExtension(reference)}; the reference was ignored.");
                    continue;
                }

                kept.Add(reference);
                Visit(byPath[reference]);
            }

            inProgress.Remove(path);
            stack.RemoveAt(stack.Count - 1);
            ordered.Add(project with
            {
                ProjectReferences = kept,
                InnerBuilds = project.InnerBuilds
                    .Select(b => b with { ProjectReferences = b.ProjectReferences.Where(r => kept.Contains(r, PathUtilities.Comparer)).ToArray() })
                    .ToArray(),
            });
        }

        foreach (var project in projects)
        {
            Visit(project);
        }

        return ordered;
    }

    private sealed class LoadState
    {
        public Dictionary<string, ProjectDefinition> Definitions { get; } = new(PathUtilities.Comparer);

        public Dictionary<string, ProjectDefinition[]> InnerBuilds { get; } = new(PathUtilities.Comparer);

        public Dictionary<string, List<ProjectDefinition>> ByAssemblyName { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Projects listed by a loaded solution (or loaded directly), with the solutions listing them.</summary>
        public Dictionary<string, List<string>> SolutionsByProject { get; } = new(PathUtilities.Comparer);

        public HashSet<string> ReportedAmbiguities { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> Attempted { get; } = new(PathUtilities.Comparer);

        public List<string> Warnings { get; } = [];
    }
}
