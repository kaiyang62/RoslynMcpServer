using Verifier = RoslynMcp.Analyzers.Tests.Infrastructure.AnalyzerVerifier<RoslynMcp.Analyzers.AsyncVoidAnalyzer>;

namespace RoslynMcp.Analyzers.Tests;

public sealed class AsyncVoidAnalyzerTests
{
    [Fact]
    public Task AsyncVoid_IsReported_ExceptEventHandlers() => Verifier.VerifyAsync("""
        using System;
        using System.Threading.Tasks;
        class C
        {
            async void [|FireAndForget|]() => await Task.Yield();
            async void OnClicked(object? sender, EventArgs e) => await Task.Yield();
        }
        """, DiagnosticIds.NoAsyncVoid);
}
