using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynMcp.Analyzers;

/// <summary>RMCP0002: private fields use _camelCase (constants and static readonly fields are exempt).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PrivateFieldNamingAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.PrivateFieldNaming);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeField, SymbolKind.Field);
    }

    private static void AnalyzeField(SymbolAnalysisContext context)
    {
        var field = (IFieldSymbol)context.Symbol;
        if (field.DeclaredAccessibility != Accessibility.Private
            || field.IsConst
            || field.IsImplicitlyDeclared
            || (field.IsStatic && field.IsReadOnly)
            || IsUnderscoreCamelCase(field.Name))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.PrivateFieldNaming, field.Locations[0], field.Name));
    }

    private static bool IsUnderscoreCamelCase(string name) =>
        name.Length >= 2 && name[0] == '_' && char.IsLower(name[1]);
}
