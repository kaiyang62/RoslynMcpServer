using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.References;

namespace RoslynMcp.Core.Workspace;

/// <summary>Maps project properties onto Roslyn compilation and parse options.</summary>
public static class CompilationSettings
{
    public static CSharpParseOptions CreateParseOptions(ProjectDefinition project)
    {
        var options = new CSharpParseOptions(
            languageVersion: ResolveLanguageVersion(project),
            documentationMode: DocumentationMode.Parse,
            preprocessorSymbols: project.DefineConstants);

        var features = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var interceptors = OptInGenerators.InterceptorNamespaces(project);
        if (interceptors.Count > 0)
        {
            features["InterceptorsNamespaces"] = string.Join(';', interceptors);
        }

        // Only opt in when the analysed project requests it, independently of the server build.
        if (project.GetProperty("Features") is { } flags)
        {
            foreach (var flag in flags.Split([';', ',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (flag.StartsWith("runtime-async=", StringComparison.OrdinalIgnoreCase))
                {
                    features["runtime-async"] = flag["runtime-async=".Length..];
                }
            }
        }

        return features.Count == 0 ? options : options.WithFeatures(features);
    }

    public static CSharpCompilationOptions CreateCompilationOptions(ProjectDefinition project)
    {
        var options = new CSharpCompilationOptions(
            HasGeneratedEntryPoint(project) ? OutputKind.DynamicallyLinkedLibrary : ResolveOutputKind(project.OutputType),
            allowUnsafe: project.AllowUnsafeBlocks,
            nullableContextOptions: ResolveNullable(project.Nullable),
            specificDiagnosticOptions: ResolveNoWarn(project.GetProperty("NoWarn")));

        return project.TargetFramework.Family == TargetFrameworkFamily.NetFramework
            ? options.WithAssemblyIdentityComparer(DesktopAssemblyIdentityComparer.Default)
            : options;
    }

    /// <summary>Uses LangVersion when set, otherwise the C# version the SDK picks for the framework.</summary>
    public static LanguageVersion ResolveLanguageVersion(ProjectDefinition project)
    {
        if (project.LangVersion is { } explicitVersion && LanguageVersionFacts.TryParse(explicitVersion, out var parsed))
        {
            return parsed;
        }

        var framework = project.TargetFramework;
        var defaultVersion = framework.Family switch
        {
            TargetFrameworkFamily.NetCore when framework.Version.Major >= 5 => (framework.Version.Major + 4).ToString(System.Globalization.CultureInfo.InvariantCulture),
            TargetFrameworkFamily.NetCore when framework.Version.Major == 3 => "8",
            TargetFrameworkFamily.NetStandard when framework.Version >= new Version(2, 1) => "8",
            TargetFrameworkFamily.Unknown => "latest",
            _ => "7.3",
        };

        return LanguageVersionFacts.TryParse(defaultVersion, out var version) ? version : LanguageVersion.Latest;
    }

    /// <summary>
    /// Test SDKs (Microsoft.NET.Test.Sdk, xUnit v3, MSTest) add a Main method to executable test projects from their
    /// MSBuild targets, which are not evaluated; compiling such projects as libraries avoids a false CS5001.
    /// </summary>
    private static bool HasGeneratedEntryPoint(ProjectDefinition project) =>
        !string.Equals(project.GetProperty("GenerateProgramFile"), "false", StringComparison.OrdinalIgnoreCase)
        && project.PackageReferences.Any(p => s_testSdkPackages.Contains(p.Id));

    private static readonly HashSet<string> s_testSdkPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.NET.Test.Sdk", "xunit.v3", "xunit.v3.core", "xunit.v3.mtp-v1", "xunit.v3.mtp-v2", "MSTest", "MSTest.Sdk", "TUnit",
    };

    private static OutputKind ResolveOutputKind(string outputType) => outputType.ToUpperInvariant() switch
    {
        "EXE" => OutputKind.ConsoleApplication,
        "WINEXE" => OutputKind.WindowsApplication,
        _ => OutputKind.DynamicallyLinkedLibrary,
    };

    private static NullableContextOptions ResolveNullable(string? nullable) => nullable?.ToUpperInvariant() switch
    {
        "ENABLE" => NullableContextOptions.Enable,
        "WARNINGS" => NullableContextOptions.Warnings,
        "ANNOTATIONS" => NullableContextOptions.Annotations,
        _ => NullableContextOptions.Disable,
    };

    /// <summary>Both the .NET SDK and legacy Microsoft.CSharp.targets suppress these assembly-unification warnings.</summary>
    private const string DefaultNoWarn = "1701;1702";

    private static Dictionary<string, ReportDiagnostic> ResolveNoWarn(string? noWarn) =>
        (DefaultNoWarn + ";" + noWarn)
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(id => id.All(char.IsDigit) ? "CS" + id.PadLeft(4, '0') : id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(id => id, _ => ReportDiagnostic.Suppress, StringComparer.OrdinalIgnoreCase);
}
