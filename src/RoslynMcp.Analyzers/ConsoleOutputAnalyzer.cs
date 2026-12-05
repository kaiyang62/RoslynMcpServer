using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace RoslynMcp.Analyzers;

/// <summary>RMCP0003: stdout is the MCP stdio transport, so nothing else may write to it.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConsoleOutputAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableHashSet<string> s_forbiddenMembers =
        ImmutableHashSet.Create("Write", "WriteLine", "Out", "OpenStandardOutput");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.NoConsoleOutput);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var console = start.Compilation.GetTypeByMetadataName("System.Console");
            if (console == null)
            {
                return;
            }

            start.RegisterOperationAction(
                operationContext => Analyze(operationContext, console, ((IInvocationOperation)operationContext.Operation).TargetMethod),
                OperationKind.Invocation);
            start.RegisterOperationAction(
                operationContext => Analyze(operationContext, console, ((IPropertyReferenceOperation)operationContext.Operation).Property),
                OperationKind.PropertyReference);
        });
    }

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol console, ISymbol member)
    {
        if (SymbolEqualityComparer.Default.Equals(member.ContainingType, console) && s_forbiddenMembers.Contains(member.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.NoConsoleOutput,
                context.Operation.Syntax.GetLocation(),
                "Console." + member.Name));
        }
    }
}
