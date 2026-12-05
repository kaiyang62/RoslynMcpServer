using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;

namespace RoslynMcp.Core.Workspace;

/// <summary>Turns a <see cref="ProjectGraph"/> into an in-memory Roslyn solution. Source text loads lazily.</summary>
public sealed class WorkspaceBuilder(
    IFileSystem fileSystem,
    ISourceFileResolver sourceResolver,
    IMetadataReferenceResolver referenceResolver,
    IMetadataReferenceProvider metadataProvider,
    IAnalyzerReferenceProvider analyzerProvider) : IWorkspaceBuilder
{
    private const string GeneratedUsingsFileName = "RoslynMcp.GlobalUsings.g.cs";

    public BuiltWorkspace Build(ProjectGraph graph, CancellationToken cancellationToken)
    {
        var warnings = new List<string>(graph.Warnings);
        var builds = new Dictionary<string, List<(TargetFramework Framework, ProjectId Id)>>(PathUtilities.Comparer);
        var duplicateNames = graph.Projects.GroupBy(p => p.Definition.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var states = new List<ProjectState>();
        var infos = new List<ProjectInfo>();

        foreach (var project in graph.Projects)
        {
            var baseName = duplicateNames.Contains(project.Definition.Name)
                ? $"{project.Definition.Name} ({Path.GetFileName(project.Definition.Directory)})"
                : project.Definition.Name;
            builds[project.Definition.FilePath] = [];

            foreach (var build in project.Builds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var definition = build.Definition;
                var name = project.InnerBuilds.Count > 0 ? $"{baseName}({definition.TargetFramework.Moniker})" : baseName;
                var id = ProjectId.CreateNewId(name);
                builds[definition.FilePath].Add((definition.TargetFramework, id));

                var references = referenceResolver.Resolve(build);
                warnings.AddRange(references.Warnings);

                var documents = sourceResolver.Resolve(definition).Select(f => CreateDocument(id, definition.Directory, f)).ToList();
                string? usingsPath = null;
                if (ImplicitUsings.Generate(definition) is { } usings)
                {
                    usingsPath = Path.Combine(definition.Directory, "obj", GeneratedUsingsFileName);
                    documents.Add(DocumentInfo.Create(
                        DocumentId.CreateNewId(id, usingsPath),
                        GeneratedUsingsFileName,
                        loader: TextLoader.From(TextAndVersion.Create(SourceText.From(usings), VersionStamp.Create())),
                        filePath: usingsPath,
                        isGenerated: true));
                }

                var editorConfigs = EditorConfigFiles(definition.Directory)
                    .Select(path => DocumentInfo.Create(DocumentId.CreateNewId(id, path), ".editorconfig", loader: new FileSystemTextLoader(fileSystem, path), filePath: path));

                infos.Add(ProjectInfo.Create(
                    id,
                    VersionStamp.Create(),
                    name: name,
                    assemblyName: definition.AssemblyName,
                    language: LanguageNames.CSharp,
                    filePath: definition.FilePath,
                    compilationOptions: CompilationSettings.CreateCompilationOptions(definition),
                    parseOptions: CompilationSettings.CreateParseOptions(definition),
                    documents: documents,
                    projectReferences: build.ProjectReferences.Select(r => new ProjectReference(SelectBuild(builds[r], definition.TargetFramework))),
                    metadataReferences: references.AssemblyPaths.Select(metadataProvider.TryGetReference).OfType<MetadataReference>(),
                    analyzerReferences: references.AnalyzerPaths.Select(analyzerProvider.TryGetReference).OfType<AnalyzerReference>())
                    .WithAnalyzerConfigDocuments(editorConfigs));
                states.Add(new ProjectState(id, build, references, usingsPath) { Owner = project });
            }
        }

        var workspace = new AdhocWorkspace(MefHostServices.DefaultHost);
        var solution = workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), graph.RootPaths[0], infos));
        return new BuiltWorkspace(solution, states, warnings.Distinct(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Every .editorconfig from the project folder up to the root; Roslyn applies "root = true" itself.</summary>
    private IEnumerable<string> EditorConfigFiles(string projectDirectory)
    {
        for (var directory = projectDirectory; !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            var candidate = Path.Combine(directory, ".editorconfig");
            if (fileSystem.FileExists(candidate))
            {
                yield return candidate;
            }
        }
    }

    /// <summary>Picks the referenced project's framework that NuGet would pick for the consumer's framework.</summary>
    private static ProjectId SelectBuild(List<(TargetFramework Framework, ProjectId Id)> candidates, TargetFramework consumer)
    {
        var best = FrameworkCompatibility.SelectBest(consumer, candidates.Select(c => c.Framework.Moniker));
        return candidates.FirstOrDefault(c => c.Framework.Moniker == best).Id ?? candidates[0].Id;
    }

    public DocumentInfo CreateDocument(ProjectId projectId, string projectDirectory, string filePath)
    {
        var relative = Path.GetRelativePath(projectDirectory, Path.GetDirectoryName(filePath)!);
        var folders = relative == "." || relative.StartsWith("..", StringComparison.Ordinal)
            ? []
            : relative.Split(Path.DirectorySeparatorChar);
        return DocumentInfo.Create(
            DocumentId.CreateNewId(projectId, filePath),
            Path.GetFileName(filePath),
            folders: folders,
            loader: new FileSystemTextLoader(fileSystem, filePath),
            filePath: filePath);
    }
}
