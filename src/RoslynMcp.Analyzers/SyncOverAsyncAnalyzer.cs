using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace RoslynMcp.Analyzers;

/// <summary>RMCP0004: no .Result, .Wait() or .GetAwaiter().GetResult() on tasks.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SyncOverAsyncAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.NoSyncOverAsync);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzePropertyReference, OperationKind.PropertyReference);
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzePropertyReference(OperationAnalysisContext context)
    {
        var reference = (IPropertyReferenceOperation)context.Operation;
        if (reference.Property.Name == "Result"
            && reference.Instance?.Type.IsAwaitableTaskType(context.Compilation) == true)
        {
            Report(context, ".Result");
        }
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;

        if (method.Name == "Wait" && invocation.Instance?.Type.IsAwaitableTaskType(context.Compilation) == true)
        {
            Report(context, ".Wait()");
            return;
        }

        if (method.Name == "GetResult"
            && invocation.Instance is IInvocationOperation { TargetMethod.Name: "GetAwaiter" } getAwaiter
            && getAwaiter.Instance?.Type.IsAwaitableTaskType(context.Compilation) == true)
        {
            Report(context, ".GetAwaiter().GetResult()");
        }
    }

    private static void Report(OperationAnalysisContext context, string pattern) =>
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.NoSyncOverAsync, context.Operation.Syntax.GetLocation(), pattern));
}
