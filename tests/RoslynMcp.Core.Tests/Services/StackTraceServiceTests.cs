using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.Services;

public sealed class StackTraceServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Resolve_MapsFramesToSourceIncludingAsyncAndLambdas()
    {
        var manager = await TestWorkspaces.LoadSdkProjectAsync(("Worker.cs", """
            namespace App.Jobs;

            public class Worker
            {
                public async Task RunAsync()
                {
                    await Task.Yield();
                    Fail();
                }

                public int Sum(int[] values) => values.Select(v => Check(v)).Sum();

                private static int Check(int value) => value < 0 ? throw new InvalidOperationException() : value;

                private void Fail() => throw new InvalidOperationException("boom");
            }
            """));
        var trace = """
            System.InvalidOperationException: boom
               at App.Jobs.Worker.Fail() in /build/agent/src/App/Worker.cs:line 15
               at App.Jobs.Worker.<RunAsync>d__0.MoveNext()
               at App.Jobs.Worker.<>c.<Sum>b__1_0(Int32 v)
               at System.Linq.Enumerable.Sum(IEnumerable`1 source)
            """;

        var frames = await new StackTraceService(manager).ResolveAsync(trace, Ct);

        Assert.Equal(4, frames.Count);
        Assert.Equal(("Fail", 15), (frames[0].Symbol!.Name, frames[0].Location!.Line));
        Assert.Equal(InMemoryFileSystem.PathOf("App/Worker.cs"), frames[0].Location!.FilePath);
        Assert.Contains("Fail()", frames[0].Location!.LineText, StringComparison.Ordinal);
        Assert.Equal("RunAsync", frames[1].Symbol!.Name);
        Assert.Equal("Sum", frames[2].Symbol!.Name);
        Assert.Null(frames[3].Symbol);
        Assert.False(frames[3].IsUserCode);
    }
}
