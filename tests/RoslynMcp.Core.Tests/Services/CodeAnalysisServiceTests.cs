using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.Services;

public sealed class CodeAnalysisServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Code = """
        namespace App;

        public class Service
        {
            private int _unusedField;
            private readonly int _used = 1;

            public int Api() => Helper(_used);

            private int Helper(int x) => x;

            private void NeverCalled() { }

            internal static class Orphan { }

            public override string ToString() => "x";

            [System.Obsolete] private void Attributed() { }

            public int Branchy(int a, bool b)
            {
                if (a > 0 && b)
                {
                    for (var i = 0; i < a; i++)
                    {
                        if (i % 2 == 0) { a--; }
                    }
                }
                else if (a < 0 || !b)
                {
                    return b ? 1 : 2;
                }

                switch (a) { case 1: return 1; case 2: return 2; default: return a; }
            }
        }
        """;

    [Fact]
    public async Task FindUnusedSymbols_ReportsUnreferencedNonPublicMembers()
    {
        var manager = await TestWorkspaces.LoadSdkProjectAsync(("Service.cs", Code));

        var unused = await new CodeAnalysisService(manager).FindUnusedSymbolsAsync(projectName: null, includePublic: false, limit: 50, Ct);

        Assert.Equal(["NeverCalled", "Orphan", "_unusedField"], unused.Select(u => u.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ComplexityMetrics_CountDecisionPoints()
    {
        var manager = await TestWorkspaces.LoadSdkProjectAsync(("Service.cs", Code));

        var metrics = await new CodeAnalysisService(manager).GetComplexityMetricsAsync(InMemoryFileSystem.PathOf("App/Service.cs"), projectName: null, minimumComplexity: 1, Ct);

        var branchy = metrics.Single(m => m.Member == "App.Service.Branchy(int, bool)");
        Assert.Equal(10, branchy.CyclomaticComplexity);
        Assert.Equal(3, branchy.MaxNesting);
        Assert.True(branchy.LineCount > 15);
        Assert.Equal("App.Service.Branchy(int, bool)", metrics[0].Member);
    }

    [Fact]
    public async Task GeneratedCode_IsListedAndReadable()
    {
        var manager = await TestWorkspaces.LoadSdkProjectAsync(("Plain.cs", "namespace App; public class Plain { }"));
        var service = new CodeAnalysisService(manager);

        var listed = await service.GetGeneratedDocumentsAsync(projectName: null, hintName: null, Ct);

        Assert.Contains(listed.Documents, d => d.HintName == "RoslynMcp.GlobalUsings.g.cs" && d.Kind == "implicit usings");
        var one = await service.GetGeneratedDocumentsAsync(projectName: null, hintName: "RoslynMcp.GlobalUsings.g.cs", Ct);
        Assert.Contains("global using global::System.Linq;", Assert.Single(one.Documents).Text, StringComparison.Ordinal);
    }
}
