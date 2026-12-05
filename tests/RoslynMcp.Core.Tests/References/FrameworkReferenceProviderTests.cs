using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.References;

public sealed class FrameworkReferenceProviderTests
{
    private static ProjectDefinition Project(string moniker, params string[] frameworkReferences) => new()
    {
        FilePath = InMemoryFileSystem.PathOf("p/P.csproj"),
        Style = ProjectStyle.Sdk,
        AssemblyName = "P",
        TargetFrameworks = [TargetFramework.Parse(moniker)],
        FrameworkReferences = frameworkReferences,
    };

    [Fact]
    public void ReferencePacks_PickMatchingMajorVersion_AndAddAspNetCore()
    {
        var fs = new InMemoryFileSystem()
            .Add("dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/ref/net8.0/System.Runtime.dll")
            .Add("dotnet/packs/Microsoft.NETCore.App.Ref/9.0.3/ref/net9.0/System.Runtime.dll")
            .Add("dotnet/packs/Microsoft.AspNetCore.App.Ref/8.0.10/ref/net8.0/Microsoft.AspNetCore.dll");
        var provider = new ReferencePackFrameworkProvider(fs, InMemoryFileSystem.PathOf("dotnet"));

        var result = provider.TryResolve(Project("net8.0", "Microsoft.AspNetCore.App"));

        Assert.NotNull(result);
        Assert.Equal(
            new[] { "dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/ref/net8.0/System.Runtime.dll", "dotnet/packs/Microsoft.AspNetCore.App.Ref/8.0.10/ref/net8.0/Microsoft.AspNetCore.dll" }
                .Select(InMemoryFileSystem.PathOf),
            result.AssemblyPaths);
    }

    [Fact]
    public void ReferencePacks_IncludeSourceGeneratorsShippedInThePack()
    {
        var fs = new InMemoryFileSystem()
            .Add("dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/ref/net8.0/System.Runtime.dll")
            .Add("dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/analyzers/dotnet/cs/System.Text.RegularExpressions.Generator.dll")
            .Add("dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/analyzers/dotnet/vb/Microsoft.Interop.Vb.dll");

        var result = new ReferencePackFrameworkProvider(fs, InMemoryFileSystem.PathOf("dotnet")).TryResolve(Project("net8.0"));

        Assert.Equal(
            [InMemoryFileSystem.PathOf("dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/analyzers/dotnet/cs/System.Text.RegularExpressions.Generator.dll")],
            result!.AnalyzerPaths);
    }

    [Fact]
    public void ReferencePacks_FallBackToNearestNewerPack()
    {
        var fs = new InMemoryFileSystem().Add("dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/ref/net8.0/System.Runtime.dll");
        var provider = new ReferencePackFrameworkProvider(fs, InMemoryFileSystem.PathOf("dotnet"));

        var result = provider.TryResolve(Project("net6.0"));

        Assert.NotNull(result);
        Assert.Contains("8.0.10", result.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReferencePacks_IgnoreNetFramework()
    {
        var fs = new InMemoryFileSystem().Add("dotnet/packs/Microsoft.NETCore.App.Ref/8.0.10/ref/net8.0/System.Runtime.dll");

        Assert.Null(new ReferencePackFrameworkProvider(fs, InMemoryFileSystem.PathOf("dotnet")).TryResolve(Project("net48")));
    }

    [Fact]
    public void NetFrameworkReferenceAssemblies_IncludeFacades_AndUseNearestVersion()
    {
        var fs = new InMemoryFileSystem()
            .Add("nuget/microsoft.netframework.referenceassemblies.net472/1.0.3/build/.NETFramework/v4.7.2/mscorlib.dll")
            .Add("nuget/microsoft.netframework.referenceassemblies.net472/1.0.3/build/.NETFramework/v4.7.2/Facades/netstandard.dll")
            .Add("nuget/microsoft.netframework.referenceassemblies.net472/1.0.3/build/.NETFramework/v4.7.2/mscorlib.xml");
        var provider = new NetFrameworkReferenceAssemblyProvider(fs, [], InMemoryFileSystem.PathOf("nuget"));

        var result = provider.TryResolve(Project("net471"));

        Assert.NotNull(result);
        Assert.Equal(
            new[] { "nuget/microsoft.netframework.referenceassemblies.net472/1.0.3/build/.NETFramework/v4.7.2/mscorlib.dll", "nuget/microsoft.netframework.referenceassemblies.net472/1.0.3/build/.NETFramework/v4.7.2/Facades/netstandard.dll" }
                .Select(InMemoryFileSystem.PathOf),
            result.AssemblyPaths);
    }

    [Fact]
    public void NetFrameworkReferenceAssemblies_ReadInstalledTargetingPacks()
    {
        var fs = new InMemoryFileSystem().Add("ra/.NETFramework/v4.8/mscorlib.dll");
        var provider = new NetFrameworkReferenceAssemblyProvider(fs, [InMemoryFileSystem.PathOf("ra/.NETFramework")], InMemoryFileSystem.PathOf("nuget"));

        var result = provider.TryResolve(Project("net48"));

        Assert.Equal([InMemoryFileSystem.PathOf("ra/.NETFramework/v4.8/mscorlib.dll")], result?.AssemblyPaths);
    }

    [Fact]
    public void FrameworkResolver_UsesFirstProviderThatAnswers_ThenRuntimeFallback()
    {
        var resolver = new FrameworkReferenceResolver([new NeverProvider(), new RuntimeFallbackFrameworkProvider()]);

        var result = resolver.Resolve(Project("net48"));

        Assert.True(result.IsFallback);
        Assert.Contains(result.AssemblyPaths, p => p.EndsWith("System.Runtime.dll", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class NeverProvider : IFrameworkReferenceProvider
    {
        public FrameworkReferences? TryResolve(ProjectDefinition project) => null;
    }
}
