using RoslynMcp.Core.Models;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.Services;

public sealed class AnalysisFeatureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Counter = """
        namespace Geometry;

        public sealed class Counter
        {
            public int Value;

            public void Run()
            {
                Value = 1;
                Value += 2;
                var copy = Value;
                Action a = Run;
                _ = nameof(Value);
                Console.WriteLine(copy);
            }
        }
        """;

    [Fact]
    public async Task FindReferences_ClassifiesEachUse_AndFiltersByKind()
    {
        var sample = await GeometrySample.CreateAsync(("Counter.cs", Counter));

        var value = Assert.Single(await sample.References.FindReferencesAsync(new SymbolQuery("Counter.Value"), 50, kinds: null, Ct));
        var writes = Assert.Single(await sample.References.FindReferencesAsync(new SymbolQuery("Counter.Value"), 50, ["write"], Ct));
        var run = Assert.Single(await sample.References.FindReferencesAsync(new SymbolQuery("Counter.Run"), 50, kinds: null, Ct));
        var circle = Assert.Single(await sample.References.FindReferencesAsync(new SymbolQuery("Circle"), 50, kinds: null, Ct));

        Assert.Equal(1, value.KindCounts["write"]);
        Assert.Equal(1, value.KindCounts["readwrite"]);
        Assert.Equal(1, value.KindCounts["read"]);
        Assert.Equal(1, value.KindCounts["nameof"]);
        Assert.Equal(9, Assert.Single(writes.References).Line);
        Assert.Equal("methodgroup", Assert.Single(run.References).Kind);
        Assert.Contains(circle.References, r => r.Kind == "creation");
        await Assert.ThrowsAnyAsync<ArgumentException>(() => sample.References.FindReferencesAsync(new SymbolQuery("Circle"), 50, ["bogus"], Ct));
    }

    [Fact]
    public async Task CallGraph_Outgoing_ExpandsInterfaceCallsIntoImplementations()
    {
        var sample = await GeometrySample.CreateAsync();
        var service = new CallGraphService(sample.Manager, sample.Resolver);

        var graph = Assert.Single(await service.GetCallGraphAsync(new SymbolQuery("AreaCalculator.Total"), new CallGraphRequest(), Ct));

        var area = Assert.Single(graph.Children, n => n.Symbol.Contains("IShape.Area", StringComparison.Ordinal));
        Assert.Equal(5, area.CallLine);
        var below = Flatten(area.Children).ToArray();
        Assert.Contains(below, n => n.Symbol.Contains("Circle.Area", StringComparison.Ordinal) && n.Note == "implementation");
        Assert.Contains(below, n => n.Symbol.Contains("Square.Area", StringComparison.Ordinal));
        Assert.DoesNotContain(graph.Children, n => n.Note == "external");
    }

    private static IEnumerable<CallGraphNode> Flatten(IEnumerable<CallGraphNode> nodes) =>
        nodes.SelectMany(n => Flatten(n.Children).Prepend(n));

    [Fact]
    public async Task CallGraph_Incoming_IncludesCallersThroughTheInterface()
    {
        var sample = await GeometrySample.CreateAsync();
        var service = new CallGraphService(sample.Manager, sample.Resolver);

        var graph = Assert.Single(await service.GetCallGraphAsync(new SymbolQuery("Circle.Area"), new CallGraphRequest("incoming", Depth: 1), Ct));

        Assert.Contains(graph.Children, n => n.Symbol.Contains("CircleArea", StringComparison.Ordinal));
        Assert.Contains(graph.Children, n => n.Symbol.Contains("Total", StringComparison.Ordinal) && n.Note!.StartsWith("via", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FlowAnalysis_ReportsInputsOutputsAndExits()
    {
        var sample = await GeometrySample.CreateAsync(("Flow.cs", """
            namespace Geometry;

            public sealed class Flow
            {
                private int _offset = 3;

                public int Compute(int a, int b)
                {
                    var sum = a + b;
                    var scaled = sum * _offset;
                    if (scaled > 100)
                    {
                        return 100;
                    }

                    return scaled + a;
                }
            }
            """));
        var service = new FlowAnalysisService(sample.Manager);
        var path = InMemoryFileSystem.PathOf("App/Flow.cs");

        var statements = await service.AnalyzeAsync(path, 9, 14, null, null, Ct);
        var expression = await service.AnalyzeAsync(path, 9, 9, 19, 24, Ct);

        Assert.Equal("3 statement(s)", statements.Analyzed);
        Assert.Equal(["this", "int a", "int b"], statements.DataFlow!.DataFlowsIn);
        Assert.Equal(["int scaled"], statements.DataFlow.DataFlowsOut);
        Assert.True(statements.DataFlow.UsesThis);
        Assert.Equal(1, statements.ControlFlow!.ReturnStatementCount);
        Assert.True(statements.ControlFlow.EndPointIsReachable);
        Assert.Equal("expression", expression.Analyzed);
        Assert.Equal(["int a", "int b"], expression.DataFlow!.ReadInside);
        Assert.Null(expression.ControlFlow);
    }
}
