using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynMcp.Core.Editing;

/// <summary>
/// Every C# refactoring and code fix that ships with Roslyn's Features assemblies (the ones Visual Studio's
/// light bulb uses), discovered from their MEF export attributes and created once; plus the IDE code-style
/// analyzers shipped in the same assemblies, and the code fixes inside analyzer packages a project references.
/// </summary>
public sealed class CodeActionCatalog
{
    private static readonly string[] s_featureAssemblies = ["Microsoft.CodeAnalysis.Features", "Microsoft.CodeAnalysis.CSharp.Features"];

    private readonly Dictionary<string, List<CodeFixProvider>> _fixesById = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, List<CodeFixProvider>>> _packageFixes = new(StringComparer.Ordinal);
    private readonly Lazy<IReadOnlyList<DiagnosticAnalyzer>> _codeStyleAnalyzers;

    public CodeActionCatalog()
    {
        var types = s_featureAssemblies.SelectMany(LoadTypes).Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false }).ToArray();
        _codeStyleAnalyzers = new(() => types
            .Where(t => typeof(DiagnosticAnalyzer).IsAssignableFrom(t) && IsCSharpExport(t.GetCustomAttribute<DiagnosticAnalyzerAttribute>()?.Languages))
            .Select(TryCreate<DiagnosticAnalyzer>)
            .OfType<DiagnosticAnalyzer>()
            .ToArray());

        Refactorings = types
            .Where(t => typeof(CodeRefactoringProvider).IsAssignableFrom(t) && IsCSharpExport(t.GetCustomAttribute<ExportCodeRefactoringProviderAttribute>()?.Languages))
            .Select(TryCreate<CodeRefactoringProvider>)
            .OfType<CodeRefactoringProvider>()
            .ToArray();

        IndexFixers(types, _fixesById);
    }

    public IReadOnlyList<CodeRefactoringProvider> Refactorings { get; }

    /// <summary>The IDE analyzers (IDExxxx code-style rules) that ship with Roslyn's Features; created on first use.</summary>
    public IReadOnlyList<DiagnosticAnalyzer> CodeStyleAnalyzers => _codeStyleAnalyzers.Value;

    /// <summary>Roslyn's fixes for a diagnostic, plus those in the project's analyzer packages (e.g. CA fixes).</summary>
    public IReadOnlyList<CodeFixProvider> FixesFor(string diagnosticId, Project? project = null)
    {
        var builtIn = _fixesById.TryGetValue(diagnosticId, out var fixes) ? fixes : [];
        if (project is null)
        {
            return builtIn;
        }

        var fromPackages = project.AnalyzerReferences
            .OfType<AnalyzerFileReference>()
            .SelectMany(r => PackageFixes(r).TryGetValue(diagnosticId, out var list) ? list : [])
            .ToArray();
        return fromPackages.Length == 0 ? builtIn : [.. builtIn, .. fromPackages];
    }

    private IReadOnlyDictionary<string, List<CodeFixProvider>> PackageFixes(AnalyzerFileReference reference) =>
        _packageFixes.GetOrAdd(reference.FullPath, _ =>
        {
            var index = new Dictionary<string, List<CodeFixProvider>>(StringComparer.Ordinal);
            Type[] types;
            try
            {
                types = reference.GetAssembly().GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.OfType<Type>().ToArray();
            }
            catch (Exception ex) when (ex is FileLoadException or FileNotFoundException or BadImageFormatException)
            {
                return index;
            }

            IndexFixers(types.Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false }), index);
            return index;
        });

    private static void IndexFixers(IEnumerable<Type> types, Dictionary<string, List<CodeFixProvider>> index)
    {
        foreach (var fixer in types
            .Where(t => typeof(CodeFixProvider).IsAssignableFrom(t) && IsCSharpExport(t.GetCustomAttribute<ExportCodeFixProviderAttribute>()?.Languages))
            .Select(TryCreate<CodeFixProvider>)
            .OfType<CodeFixProvider>())
        {
            foreach (var id in SafeFixableIds(fixer))
            {
                if (!index.TryGetValue(id, out var list))
                {
                    index[id] = list = [];
                }

                list.Add(fixer);
            }
        }
    }

    private static Type[] LoadTypes(string assemblyName)
    {
        try
        {
            return Assembly.Load(new AssemblyName(assemblyName)).GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>().ToArray();
        }
        catch (FileNotFoundException)
        {
            return [];
        }
    }

    private static bool IsCSharpExport(string[]? languages) => languages?.Contains(LanguageNames.CSharp, StringComparer.Ordinal) == true;

    private static T? TryCreate<T>(Type type)
        where T : class
    {
        try
        {
            // Providers are MEF parts with parameterless (often non-public, [Obsolete]) importing constructors.
            return type.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes) is null
                ? null
                : Activator.CreateInstance(type, nonPublic: true) as T;
        }
        catch (TargetInvocationException)
        {
            return null;
        }
        catch (MissingMethodException)
        {
            return null;
        }
    }

    private static ImmutableArray<string> SafeFixableIds(CodeFixProvider fixer)
    {
        try
        {
            return fixer.FixableDiagnosticIds;
        }
        catch (InvalidOperationException)
        {
            return [];
        }
        catch (NotSupportedException)
        {
            return [];
        }
    }
}
