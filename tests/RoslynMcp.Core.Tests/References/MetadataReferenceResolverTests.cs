using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.References;

public sealed class MetadataReferenceResolverTests
{
    [Fact]
    public void Resolve_CombinesFrameworkPackagesAndHintPaths_AndWarnsAboutUnresolved()
    {
        var fs = new InMemoryFileSystem()
            .Add("fx/mscorlib.dll")
            .Add("fx/System.Xml.dll")
            .Add("lib/ThirdParty.dll")
            .Add("lib/System.Xml.dll");
        var framework = new FrameworkReferenceResolver([new FixedProvider(InMemoryFileSystem.PathOf("fx/mscorlib.dll"), InMemoryFileSystem.PathOf("fx/System.Xml.dll"))]);
        var resolver = new MetadataReferenceResolver(fs, framework, new PackageReferenceResolver(fs, InMemoryFileSystem.PathOf("nuget")));
        var project = new LoadedProject(
            new ProjectDefinition
            {
                FilePath = InMemoryFileSystem.PathOf("app/App.csproj"),
                Style = ProjectStyle.Legacy,
                AssemblyName = "App",
                TargetFrameworks = [TargetFramework.Parse("net48")],
            },
            ProjectReferences: [],
            AssemblyReferences:
            [
                new AssemblyReference("System.Xml", null),
                new AssemblyReference("ThirdParty", InMemoryFileSystem.PathOf("lib/ThirdParty.dll")),
                new AssemblyReference("System.Xml", InMemoryFileSystem.PathOf("lib/System.Xml.dll")),
                new AssemblyReference("NotBuilt", InMemoryFileSystem.PathOf("out/NotBuilt.dll")),
                new AssemblyReference("Some.Gac.Only", null),
            ],
            IsInSolution: true);

        var result = resolver.Resolve(project);

        Assert.Equal(
            new[] { "fx/mscorlib.dll", "fx/System.Xml.dll", "lib/ThirdParty.dll" }.Select(InMemoryFileSystem.PathOf),
            result.AssemblyPaths);
        Assert.Equal("fixed", result.FrameworkSource);
        Assert.Contains(result.Warnings, w => w.Contains("NotBuilt", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, w => w.Contains("Some.Gac.Only", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("EnableConfigurationBindingGenerator", true)]
    [InlineData("PublishAot", true)]
    public void Resolve_OptInGenerators_AreOnlyIncludedWhenEnabled(string? enablingProperty, bool included)
    {
        const string binder = "nuget/binder/analyzers/dotnet/cs/Microsoft.Extensions.Configuration.Binder.SourceGeneration.dll";
        const string regex = "fx/analyzers/System.Text.RegularExpressions.Generator.dll";
        var fs = new InMemoryFileSystem();
        var framework = new FrameworkReferenceResolver([new FixedProvider() { Analyzers = [InMemoryFileSystem.PathOf(regex), InMemoryFileSystem.PathOf(binder)] }]);
        var resolver = new MetadataReferenceResolver(fs, framework, new PackageReferenceResolver(fs, InMemoryFileSystem.PathOf("nuget")));
        var definition = new ProjectDefinition
        {
            FilePath = InMemoryFileSystem.PathOf("app/App.csproj"),
            Style = ProjectStyle.Sdk,
            AssemblyName = "App",
            TargetFrameworks = [TargetFramework.Parse("net8.0")],
            Properties = enablingProperty is null ? new Dictionary<string, string>() : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [enablingProperty] = "true" },
        };

        var result = resolver.Resolve(new LoadedProject(definition, [], [], true));

        Assert.Contains(InMemoryFileSystem.PathOf(regex), result.AnalyzerPaths);
        Assert.Equal(included, result.AnalyzerPaths.Contains(InMemoryFileSystem.PathOf(binder)));
    }

    private sealed class FixedProvider(params string[] paths) : IFrameworkReferenceProvider
    {
        public IReadOnlyList<string> Analyzers { get; init; } = [];

        public FrameworkReferences? TryResolve(ProjectDefinition project) => new(paths, "fixed") { AnalyzerPaths = Analyzers };
    }
}
