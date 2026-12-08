using System.Globalization;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>The .NET SDK's built-in code analyzers (CA rules) for a project, and the rule set its AnalysisLevel selects.</summary>
/// <param name="AnalyzerPaths">Microsoft.CodeAnalysis(.CSharp).NetAnalyzers.dll, when the project enables .NET analyzers.</param>
/// <param name="GlobalConfigPaths">The SDK's analysislevel_X_mode.globalconfig, which sets each CA rule's default severity.</param>
public sealed record SdkAnalyzers(IReadOnlyList<string> AnalyzerPaths, IReadOnlyList<string> GlobalConfigPaths)
{
    public static SdkAnalyzers None { get; } = new([], []);
}

public interface ISdkAnalyzerProvider
{
    SdkAnalyzers Resolve(ProjectDefinition project);
}

/// <summary>
/// Mirrors Microsoft.NET.Sdk.Analyzers.targets: .NET analyzers are on for SDK-style projects whose effective
/// AnalysisLevel is 5 or more (by default the target framework's version, so net5.0+), or when EnableNETAnalyzers
/// is true. AnalysisLevel ("8", "latest", "latest-recommended") and AnalysisMode pick the rule configuration.
/// </summary>
public sealed class SdkAnalyzerProvider(IFileSystem fileSystem, string dotnetRoot) : ISdkAnalyzerProvider
{
    private static readonly string[] s_analyzerFiles = ["Microsoft.CodeAnalysis.NetAnalyzers.dll", "Microsoft.CodeAnalysis.CSharp.NetAnalyzers.dll"];

    private readonly Lazy<string?> _sdkDirectory = new(() => FindSdkDirectory(fileSystem, dotnetRoot));

    public SdkAnalyzers Resolve(ProjectDefinition project)
    {
        if (_sdkDirectory.Value is not { } sdk)
        {
            return SdkAnalyzers.None;
        }

        var analyzersDirectory = Path.Combine(sdk, "Sdks", "Microsoft.NET.Sdk", "analyzers");
        var configDirectory = Path.Combine(analyzersDirectory, "build", "config");
        var latest = LatestLevel(configDirectory);
        var (level, mode) = EffectiveLevel(project, latest);
        var enabled = project.GetProperty("EnableNETAnalyzers") is { } explicitSetting
            ? IsTrue(explicitSetting)
            : project.Style == ProjectStyle.Sdk && level >= 5;
        if (!enabled)
        {
            return SdkAnalyzers.None;
        }

        var paths = s_analyzerFiles
            .Select(f => Path.Combine(analyzersDirectory, f))
            .Where(fileSystem.FileExists)
            .ToArray();

        // With no level (e.g. .NET Framework with EnableNETAnalyzers), the analyzers' own defaults apply.
        var configs = new List<string>();
        if (level > 0)
        {
            var warnAsError = IsTrue(project.GetProperty("CodeAnalysisTreatWarningsAsErrors")) ? "_warnaserror" : string.Empty;
            var version = level.ToString(CultureInfo.InvariantCulture);
            var config = Path.Combine(configDirectory, $"analysislevel_{version}_{mode}{warnAsError}.globalconfig".ToLowerInvariant());
            if (fileSystem.FileExists(config))
            {
                configs.Add(config);
            }
        }

        return new SdkAnalyzers(paths, configs);
    }

    /// <summary>The analysis level as a major version (0 when none applies) and the rule bucket ("default", "recommended", ...).</summary>
    internal static (int Level, string Mode) EffectiveLevel(ProjectDefinition project, int latest)
    {
        var analysisLevel = project.GetProperty("AnalysisLevel")?.Trim() ?? string.Empty;
        var prefix = analysisLevel;
        var suffix = string.Empty;
        var dash = analysisLevel.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0)
        {
            prefix = analysisLevel[..dash];
            suffix = analysisLevel[(dash + 1)..];
        }

        var level = prefix.ToUpperInvariant() switch
        {
            "" => project.TargetFramework.Family == TargetFrameworkFamily.NetCore && project.TargetFramework.Version.Major >= 5
                ? Math.Min(project.TargetFramework.Version.Major, latest)
                : 0,
            "NONE" => 4,
            "LATEST" => latest,
            "PREVIEW" => latest,
            _ => double.TryParse(prefix, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? (int)number : 0,
        };

        var mode = suffix.Length > 0 ? suffix : project.GetProperty("AnalysisMode") ?? "Default";
        mode = mode.ToUpperInvariant() switch
        {
            "ALLENABLEDBYDEFAULT" => "all",
            "ALLDISABLEDBYDEFAULT" => "none",
            _ => mode.ToLowerInvariant(),
        };
        return (level, mode);
    }

    private int LatestLevel(string configDirectory) =>
        fileSystem.DirectoryExists(configDirectory)
            ? fileSystem.EnumerateFiles(configDirectory)
                .Select(f => Path.GetFileName(f).Split('_'))
                .Where(parts => parts.Length >= 3 && parts[0] == "analysislevel")
                .Select(parts => int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var level) ? level : 0)
                .DefaultIfEmpty(0)
                .Max()
            : 0;

    /// <summary>The newest installed SDK that ships the analyzers.</summary>
    private static string? FindSdkDirectory(IFileSystem fileSystem, string dotnetRoot)
    {
        var sdkRoot = Path.Combine(dotnetRoot, "sdk");
        if (!fileSystem.DirectoryExists(sdkRoot))
        {
            return null;
        }

        return fileSystem.EnumerateDirectories(sdkRoot)
            .Select(d => (Directory: d, Version: Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : null))
            .Where(d => d.Version is not null && fileSystem.DirectoryExists(Path.Combine(d.Directory, "Sdks", "Microsoft.NET.Sdk", "analyzers")))
            .OrderByDescending(d => d.Version)
            .Select(d => d.Directory)
            .FirstOrDefault();
    }

    private static bool IsTrue(string? value) => string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
}
