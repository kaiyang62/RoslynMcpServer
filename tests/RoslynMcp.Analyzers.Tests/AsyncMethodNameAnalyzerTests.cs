using Verifier = RoslynMcp.Analyzers.Tests.Infrastructure.AnalyzerVerifier<RoslynMcp.Analyzers.AsyncMethodNameAnalyzer>;

namespace RoslynMcp.Analyzers.Tests;

public sealed class AsyncMethodNameAnalyzerTests
{
    [Fact]
    public Task TaskReturningMethod_WithoutAsyncSuffix_IsReported() => Verifier.VerifyAsync("""
        using System.Threading.Tasks;
        class C
        {
            public Task [|Load|]() => Task.CompletedTask;
            public ValueTask<int> [|Count|]() => default;
        }
        """, DiagnosticIds.AsyncMethodNameSuffix);

    [Fact]
    public Task TaskReturningMethod_WithAsyncSuffix_IsNotReported() => Verifier.VerifyAsync("""
        using System.Threading.Tasks;
        class C
        {
            public Task LoadAsync() => Task.CompletedTask;
            public void Load() { }
        }
        """, DiagnosticIds.AsyncMethodNameSuffix);

    [Fact]
    public Task OverridesAndEntryPoints_AreNotReported() => Verifier.VerifyAsync("""
        using System.Threading.Tasks;
        abstract class Base { public abstract Task [|Run|](); }
        class Derived : Base { public override Task Run() => Task.CompletedTask; }
        class Program { static Task Main() => Task.CompletedTask; }
        """, DiagnosticIds.AsyncMethodNameSuffix);

    [Fact]
    public Task TopLevelStatementsWithAwait_AreNotReported() => Verifier.VerifyAsync(
        "await System.Threading.Tasks.Task.Yield();",
        DiagnosticIds.AsyncMethodNameSuffix,
        Microsoft.CodeAnalysis.OutputKind.ConsoleApplication);

    [Fact]
    public Task TestMethods_AreNotReported() => Verifier.VerifyAsync("""
        using System;
        using System.Threading.Tasks;
        class FactAttribute : Attribute { }
        class Tests { [Fact] public Task Loads_File() => Task.CompletedTask; }
        """, DiagnosticIds.AsyncMethodNameSuffix);
}
