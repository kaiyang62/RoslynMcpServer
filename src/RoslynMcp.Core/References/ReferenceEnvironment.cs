using RoslynMcp.Core.IO;

namespace RoslynMcp.Core.References;

/// <summary>Machine-specific locations used to find reference assemblies.</summary>
public sealed record ReferenceEnvironment(string DotNetRoot, string NuGetPackagesRoot, IReadOnlyList<string> NetFrameworkRoots)
{
    /// <summary>Detects locations from environment variables and the running runtime.</summary>
    public static ReferenceEnvironment Detect()
    {
        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root
            ? root
            : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", ".."));

        var nuget = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } packages
            ? packages
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

        var frameworkRoots = new List<string>();
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrEmpty(programFilesX86))
        {
            frameworkRoots.Add(Path.Combine(programFilesX86, "Reference Assemblies", "Microsoft", "Framework", ".NETFramework"));
        }

        frameworkRoots.Add("/Library/Frameworks/Mono.framework/Versions/Current/lib/mono");
        frameworkRoots.Add("/usr/lib/mono");
        return new ReferenceEnvironment(dotnetRoot, nuget, frameworkRoots);
    }

    /// <summary>The default provider chain: exact reference assemblies first, the running runtime last.</summary>
    public IReadOnlyList<IFrameworkReferenceProvider> CreateFrameworkProviders(IFileSystem fileSystem) =>
    [
        new ReferencePackFrameworkProvider(fileSystem, DotNetRoot),
        new NetStandardLibraryProvider(fileSystem, NuGetPackagesRoot),
        new NetFrameworkReferenceAssemblyProvider(fileSystem, NetFrameworkRoots, NuGetPackagesRoot),
        new RuntimeFallbackFrameworkProvider(),
    ];
}
