using Verifier = RoslynMcp.Analyzers.Tests.Infrastructure.AnalyzerVerifier<RoslynMcp.Analyzers.PrivateFieldNamingAnalyzer>;

namespace RoslynMcp.Analyzers.Tests;

public sealed class PrivateFieldNamingAnalyzerTests
{
    [Fact]
    public Task PrivateField_NotUnderscoreCamelCase_IsReported() => Verifier.VerifyAsync("""
        class C
        {
            private int [|count|];
            private readonly string [|Name|] = "";
            private static int [|s_total|];
            private int _ok;
            public int Public;
            private const int MaxValue = 1;
            private static readonly int SharedDefault = 1;
            int M() => count + _ok + Name.Length + s_total + SharedDefault + MaxValue;
        }
        """, DiagnosticIds.PrivateFieldNaming);
}
