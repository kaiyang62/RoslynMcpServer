using Verifier = RoslynMcp.Analyzers.Tests.Infrastructure.AnalyzerVerifier<RoslynMcp.Analyzers.SyncOverAsyncAnalyzer>;

namespace RoslynMcp.Analyzers.Tests;

public sealed class SyncOverAsyncAnalyzerTests
{
    [Fact]
    public Task BlockingOnTasks_IsReported() => Verifier.VerifyAsync("""
        using System.Threading.Tasks;
        class C
        {
            async Task<int> GetAsync() { await Task.Yield(); return 1; }
            void M()
            {
                var a = [|GetAsync().Result|];
                [|GetAsync().Wait()|];
                var b = [|GetAsync().GetAwaiter().GetResult()|];
                var c = new System.Lazy<int>(() => 1).Value;
            }
        }
        """, DiagnosticIds.NoSyncOverAsync);
}
