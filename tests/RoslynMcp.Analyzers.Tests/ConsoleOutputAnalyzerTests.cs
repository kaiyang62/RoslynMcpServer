using Verifier = RoslynMcp.Analyzers.Tests.Infrastructure.AnalyzerVerifier<RoslynMcp.Analyzers.ConsoleOutputAnalyzer>;

namespace RoslynMcp.Analyzers.Tests;

public sealed class ConsoleOutputAnalyzerTests
{
    [Fact]
    public Task WritingToStandardOutput_IsReported() => Verifier.VerifyAsync("""
        using System;
        class C
        {
            void M()
            {
                [|Console.WriteLine("x")|];
                [|Console.Write(1)|];
                var writer = [|Console.Out|];
                Console.Error.WriteLine("stderr is fine");
            }
        }
        """, DiagnosticIds.NoConsoleOutput);
}
