using Microsoft.Extensions.DependencyInjection;
using RoslynMcp.Core.Editing;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Server.Hosting;

/// <summary>The composition root: the only place that knows concrete implementations.</summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRoslynMcpCore(this IServiceCollection services, RoslynMcpOptions options, ReferenceEnvironment? environment = null)
    {
        environment ??= ReferenceEnvironment.Detect();

        services.AddSingleton<IFileSystem, PhysicalFileSystem>();
        var workingDirectory = options.WorkingDirectory ?? Environment.CurrentDirectory;
        services.AddSingleton(new ProjectEvaluationOptions
        {
            Configuration = options.Configuration,
            AnalyzeAllTargetFrameworks = options.AllTargetFrameworks,
            ProjectSearchRoots = (options.SearchRoots ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(root => Path.GetFullPath(root, workingDirectory))
                .ToArray(),
        });
        services.AddSingleton(environment);

        // Project system
        services.AddSingleton<ISolutionFileReader, SolutionFileReader>();
        services.AddSingleton<IProjectFileReader, ProjectFileReader>();
        services.AddSingleton<IOutputAssemblyProjectLocator, OutputAssemblyProjectLocator>();
        services.AddSingleton<IProjectIndex, ProjectIndex>();
        services.AddSingleton<IProjectGraphLoader, ProjectGraphLoader>();
        services.AddSingleton<ISourceFileResolver, SourceFileResolver>();

        // References
        services.AddSingleton<IFrameworkReferenceResolver>(sp =>
            new FrameworkReferenceResolver(environment.CreateFrameworkProviders(sp.GetRequiredService<IFileSystem>())));
        services.AddSingleton<IPackageReferenceResolver>(sp =>
            new PackageReferenceResolver(sp.GetRequiredService<IFileSystem>(), environment.NuGetPackagesRoot));
        services.AddSingleton<ISdkAnalyzerProvider>(sp => new SdkAnalyzerProvider(sp.GetRequiredService<IFileSystem>(), environment.DotNetRoot));
        services.AddSingleton<IMetadataReferenceResolver, MetadataReferenceResolver>();
        services.AddSingleton<IMetadataReferenceProvider, CachingMetadataReferenceProvider>();
        services.AddSingleton<IAnalyzerReferenceProvider, IsolatedAnalyzerReferenceProvider>();

        // Workspace
        services.AddSingleton<IWorkspaceBuilder, WorkspaceBuilder>();
        services.AddSingleton(new WorkspaceManagerOptions
        {
            InitialPath = options.Solution,
            WorkingDirectory = workingDirectory,
        });
        services.AddSingleton<WorkspaceManager>();
        services.AddSingleton<IWorkspaceManager>(sp => sp.GetRequiredService<WorkspaceManager>());
        services.AddSingleton<ISolutionProvider>(sp => sp.GetRequiredService<WorkspaceManager>());

        // Queries
        services.AddSingleton<ISymbolResolver, SymbolResolver>();
        services.AddSingleton<ISymbolSearchService, SymbolSearchService>();
        services.AddSingleton<ISymbolNavigationService, SymbolNavigationService>();
        services.AddSingleton<IReferenceService, ReferenceService>();
        services.AddSingleton<ICallGraphService, CallGraphService>();
        services.AddSingleton<IAnalyzerService, AnalyzerService>();
        services.AddSingleton<IDocumentService, DocumentService>();
        services.AddSingleton<IStackTraceService, StackTraceService>();
        services.AddSingleton<ICodeAnalysisService, CodeAnalysisService>();
        services.AddSingleton<IFlowAnalysisService, FlowAnalysisService>();
        services.AddSingleton<IChangeValidationService, ChangeValidationService>();
        services.AddSingleton<ISemanticContextService, SemanticContextService>();
        services.AddSingleton<IImpactService, ImpactService>();

        // Editing
        services.AddSingleton<ISolutionChangeApplier, SolutionChangeApplier>();
        services.AddSingleton<IRenameService, RenameService>();
        services.AddSingleton<CodeActionCatalog>();
        services.AddSingleton<ICodeActionService, CodeActionService>();
        services.AddSingleton<IFixAllService, FixAllService>();
        services.AddSingleton<IChangeSignatureService, ChangeSignatureService>();
        services.AddSingleton<IExtractInterfaceService, ExtractInterfaceService>();
        services.AddSingleton<IFormattingService, FormattingService>();
        return services;
    }
}
