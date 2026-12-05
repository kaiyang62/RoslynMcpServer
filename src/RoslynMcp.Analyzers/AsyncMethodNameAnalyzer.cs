using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynMcp.Analyzers;

/// <summary>RMCP0001: methods returning Task/ValueTask must end with "Async".</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsyncMethodNameAnalyzer : DiagnosticAnalyzer
{
    private static readonly string[] s_testAttributeSuffixes = { "Fact", "Theory", "Test", "TestMethod", "TestCase" };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.AsyncMethodNameSuffix);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;
        if (method.MethodKind != MethodKind.Ordinary
            || method.IsOverride
            || method.IsImplicitlyDeclared
            || method.Name.EndsWith("Async", StringComparison.Ordinal)
            || IsEntryPoint(method)
            || IsTestMethod(method)
            || !method.ReturnType.IsAwaitableTaskType(context.Compilation))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.AsyncMethodNameSuffix, method.Locations[0], method.Name));
    }

    /// <summary>A user-written Main, or the "&lt;Main&gt;$" method synthesized for top-level statements.</summary>
    private static bool IsEntryPoint(IMethodSymbol method) =>
        method.IsStatic && (method.Name == "Main" || method.Name == WellKnownMemberNames.TopLevelStatementsEntryPointMethodName);

    private static bool IsTestMethod(IMethodSymbol method) =>
        method.GetAttributes().Any(attribute =>
        {
            var name = attribute.AttributeClass?.Name ?? string.Empty;
            if (name.EndsWith("Attribute", StringComparison.Ordinal))
            {
                name = name.Substring(0, name.Length - "Attribute".Length);
            }

            return s_testAttributeSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal));
        });
}
