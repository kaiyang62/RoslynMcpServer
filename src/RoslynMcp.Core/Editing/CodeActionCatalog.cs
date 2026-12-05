using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;

namespace RoslynMcp.Core.Editing;

/// <summary>
/// Every C# refactoring and code fix that ships with Roslyn's Features assemblies (the ones Visual Studio's
/// light bulb uses), discovered from their MEF export attributes and created once.
/// </summary>
public sealed class CodeActionCatalog
{
    private static readonly string[] s_featureAssemblies = ["Microsoft.CodeAnalysis.Features", "Microsoft.CodeAnalysis.CSharp.Features"];

    private readonly Dictionary<string, List<CodeFixProvider>> _fixesById = new(StringComparer.Ordinal);

    public CodeActionCatalog()
    {
        var types = s_featureAssemblies.SelectMany(LoadTypes).Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false }).ToArray();

        Refactorings = types
            .Where(t => typeof(CodeRefactoringProvider).IsAssignableFrom(t) && IsCSharpExport(t.GetCustomAttribute<ExportCodeRefactoringProviderAttribute>()?.Languages))
            .Select(TryCreate<CodeRefactoringProvider>)
            .OfType<CodeRefactoringProvider>()
            .ToArray();

        foreach (var fixer in types
            .Where(t => typeof(CodeFixProvider).IsAssignableFrom(t) && IsCSharpExport(t.GetCustomAttribute<ExportCodeFixProviderAttribute>()?.Languages))
            .Select(TryCreate<CodeFixProvider>)
            .OfType<CodeFixProvider>())
        {
            foreach (var id in SafeFixableIds(fixer))
            {
                if (!_fixesById.TryGetValue(id, out var list))
                {
                    _fixesById[id] = list = [];
                }

                list.Add(fixer);
            }
        }
    }

    public IReadOnlyList<CodeRefactoringProvider> Refactorings { get; }

    public IReadOnlyList<CodeFixProvider> FixesFor(string diagnosticId) =>
        _fixesById.TryGetValue(diagnosticId, out var fixes) ? fixes : [];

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
