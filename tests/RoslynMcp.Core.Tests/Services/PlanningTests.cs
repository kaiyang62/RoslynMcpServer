using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.Services;

public sealed class PlanningTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Example = """
        namespace Xunit { public class FactAttribute : Attribute { } }
        namespace NUnit.Framework { public class TestCaseAttribute(int n) : Attribute { } }
        namespace Microsoft.VisualStudio.TestTools.UnitTesting { public class TestMethodAttribute : Attribute { } }
        namespace Demo
        {
            public interface IJob { int Run(); }
            public class Job : IJob { public int Run() => 42; }
            public class Checks
            {
                private int Helper(IJob job) => job.Run();
                [Xunit.Fact] public void Direct() => new Job().Run();
                [NUnit.Framework.TestCase(1)] public void Indirect(int n) => Helper(new Job());
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod] public void ViaLambda()
                {
                    Action action = () => new Job().Run();
                    action();
                }
                public void LooksLikeTest() => new Job().Run();
            }
        }
        """;

    [Fact]
    public async Task FindTests_UsesAttributesAndFollowsInterfacesAndLambdas()
    {
        using var manager = await TestWorkspaces.LoadSdkProjectAsync(("Jobs.cs", Example));
        var service = new ImpactService(manager, new SymbolResolver());
        var query = new SymbolQuery("Demo.Job.Run");
        var direct = Assert.Single(await service.FindTestsAsync(query, new ImpactRequest(Depth: 1), Ct));
        var all = Assert.Single(await service.FindTestsAsync(query, new ImpactRequest(), Ct));

        Assert.Equal(2, direct.TotalCount);
        Assert.Equal(3, all.TotalCount);
        var test = Assert.Single(all.Tests, t => t.Framework == "NUnit");
        Assert.Equal("FullyQualifiedName=Demo.Checks.Indirect", test.Filter);
        Assert.Equal(3, test.Path.Length);
        Assert.Contains("Helper", test.Path[1], StringComparison.Ordinal);
        Assert.Contains(all.Tests, t => t.Framework == "MSTest");
        Assert.Contains(all.Tests, t => t.Framework == "xUnit");
    }

    [Fact]
    public async Task Impact_ReportsContractsAndLimitsTraversal()
    {
        using var manager = await TestWorkspaces.LoadSdkProjectAsync(("Jobs.cs", Example));
        var service = new ImpactService(manager, new SymbolResolver());
        var report = Assert.Single(await service.AnalyzeAsync(new SymbolQuery("Demo.IJob.Run"), "returnType", new ImpactRequest(Limit: 1), Ct));
        Assert.Contains("Demo.Job.Run()", report.Implementations);
        Assert.Contains("Demo.IJob.Run()", report.InterfaceContracts);
        Assert.Equal("high", report.RiskLevel);
        Assert.True(report.Truncated);
        Assert.False(report.NodeLimitReached);
        Assert.Null(Assert.Single(report.Sites).Site.LineText);
        var limited = Assert.Single(await service.AnalyzeAsync(new SymbolQuery("Demo.Job.Run"), "general", new ImpactRequest(MaxNodes: 1), Ct));
        Assert.True(limited.Truncated);
        Assert.True(limited.NodeLimitReached);
        Assert.Equal(1, limited.TotalCount);
    }

    [Fact]
    public async Task SemanticContext_ReportsFlowTypesScopeAndConstraints()
    {
        using var manager = await TestWorkspaces.LoadSdkProjectAsync(("Text.cs", """
            namespace Demo;
            class Service<T> where T : class
            {
                public async Task<object> M(string? value)
                {
                    if (value is null) throw new Exception();
                    var local = value;
                    object result = value;
                    return result;
                }
            }
            """));
        var service = new SemanticContextService(manager);
        var path = InMemoryFileSystem.PathOf("App/Text.cs");
        var context = Assert.Single(await service.GetAsync(path, 8, 25, true, 50, 0, Ct));
        Assert.True(context.IsAsync);
        Assert.Equal("Demo.Service<T>", context.ContainingType);
        Assert.Equal("where T : class", Assert.Single(context.Constraints));
        Assert.Equal("NotNull", context.Expression!.Nullability);
        Assert.Equal("object", context.Expression.ConvertedType);
        Assert.Contains(context.Scope, s => s.Name == "local" && s.Type == "string?");
        Assert.Contains(context.Scope, s => s.Name == "Aggregate");
        Assert.Contains(context.Scope, s => s.Name == "value" && s.Kind == "parameter");
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetAsync(path, 8, 100, false, 50, 0, Ct));
    }

    [Fact]
    public async Task SemanticContext_OnAMethodName_ReportsInvocationResultAndConversion()
    {
        const string code = "class Api { static long Parse(string s) => int.Parse(s); }";
        using var manager = await TestWorkspaces.LoadSdkProjectAsync(("Api.cs", code));
        var service = new SemanticContextService(manager);
        var column = code.IndexOf("Parse(s)", StringComparison.Ordinal) + 1;
        var context = Assert.Single(await service.GetAsync(InMemoryFileSystem.PathOf("App/Api.cs"), 1, column, false, 10, 0, Ct));
        Assert.Equal("Invocation", context.Expression!.Operation);
        Assert.Equal("int", context.Expression.Type);
        Assert.Equal("long", context.Expression.ConvertedType);
    }

    [Fact]
    public async Task ValidateChanges_AccountsForDownstreamErrorsAndNeverModifiesWorkspace()
    {
        var fs = new InMemoryFileSystem()
            .Add("Api/Api.csproj", TestWorkspaces.SdkProject)
            .Add("Api/Api.cs", "public class Api { public static int Value => 0; }")
            .Add("App/App.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="../Api/Api.csproj" /></ItemGroup>
                </Project>
                """)
            .Add("App/App.cs", "class App { int Number => Api.Value; }");
        using var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), Ct);
        var service = new ChangeValidationService(manager, new AnalyzerService(new CodeActionCatalog()));
        var change = new ProposedChange(InMemoryFileSystem.PathOf("Api/Api.cs"), "public class Api { public static string Value => string.Empty; }");
        var app = new ProposedChange(InMemoryFileSystem.PathOf("App/App.cs"), "class App { string Text => Api.Value; }");
        var invalid = await service.ValidateAsync([change], true, false, 100, 0, false, Ct);
        Assert.False(invalid.Valid);
        Assert.Equal("CS0029", Assert.Single(invalid.Introduced.Diagnostics).Id);
        Assert.True((await service.ValidateAsync([change], false, false, 100, 0, false, Ct)).Valid);
        Assert.True((await service.ValidateAsync([change, app], true, true, 100, 0, false, Ct)).Valid);
        await Assert.ThrowsAsync<ArgumentException>(() => service.ValidateAsync([change, change], true, false, 100, 0, false, Ct));
        Assert.Contains("int Value", fs.Read("Api/Api.cs"), StringComparison.Ordinal);
        var report = await new DocumentService(manager, fs).GetDiagnosticsAsync(new DiagnosticsRequest(), Ct);
        Assert.Equal(0, report.ErrorCount);
    }

    [Fact]
    public async Task ValidateChanges_MatchesShiftedDiagnosticsAndCountsDuplicates()
    {
        const string code = "class C { int A => Missing; int B => Missing; int C1 => Other; }";
        using var manager = await TestWorkspaces.LoadSdkProjectAsync(("C.cs", code));
        var service = new ChangeValidationService(manager, new AnalyzerService(new CodeActionCatalog()));
        var change = new ProposedChange(InMemoryFileSystem.PathOf("App/C.cs"), "\nclass C { int A => Missing; }");
        var report = await service.ValidateAsync([change], true, false, 1, 0, false, Ct);
        Assert.True(report.Valid);
        Assert.Equal(2, report.Resolved.ErrorCount);
        Assert.True(report.Resolved.Truncated);
        Assert.Single(report.Resolved.Diagnostics);
    }

    [Fact]
    public async Task Dependencies_PreserveAnEntireCycleBeforeRemovingTheBackEdge()
    {
        var fs = new InMemoryFileSystem();
        foreach (var (from, to) in new[] { ("A", "B"), ("B", "C"), ("C", "A") })
        {
            fs.Add($"{from}/{from}.csproj", $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="../{to}/{to}.csproj" /></ItemGroup>
                </Project>
                """);
        }

        using var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("A/A.csproj"), Ct);
        var graph = await manager.GetProjectDependenciesAsync(null, true, Ct);
        Assert.Equal(["A", "B", "C", "A"], Assert.Single(graph.Cycles).Select(Path.GetFileNameWithoutExtension));
        Assert.Equal(["A", "B"], graph.Projects.Single(p => p.Project == "C").Dependents);
        var direct = await manager.GetProjectDependenciesAsync("A", false, Ct);
        Assert.Equal(["B"], Assert.Single(direct.Projects).Dependencies);
    }

    [Fact]
    public async Task ValidateChanges_DoesNotCancelIdenticalErrorsInDifferentMembers()
    {
        using var manager = await TestWorkspaces.LoadSdkProjectAsync(("C.cs", "class C { int A => Missing; int B => 1; }"));
        var service = new ChangeValidationService(manager, new AnalyzerService(new CodeActionCatalog()));
        var change = new ProposedChange(InMemoryFileSystem.PathOf("App/C.cs"), "class C { int A => 1; int B => Missing; }");
        var report = await service.ValidateAsync([change], true, false, 1, 0, false, Ct);
        Assert.False(report.Valid);
        Assert.Equal(1, report.Introduced.ErrorCount);
        Assert.Equal(1, report.Resolved.ErrorCount);
    }

    [Fact]
    public async Task Paging_AppliesAfterFilteringAndKeepsTotals()
    {
        var sample = await GeometrySample.CreateAsync(("Broken.cs", "class Broken { int A => Missing; int B => Unknown; }"));
        var all = await sample.Search.SearchAsync("a", null, 50, Ct);
        var page = await sample.Search.SearchAsync("a", null, new SymbolOutput("compact", IncludeSource: true, Limit: 1, Offset: 1), Ct);
        var item = Assert.Single(page);
        Assert.Equal(all[1].DisplayName, item.DisplayName);
        Assert.Null(item.Assembly);
        Assert.NotNull(item.Locations[0].LineText);
        var request = new DiagnosticsRequest(Limit: 1, Offset: 1, IncludeSource: false);
        var diagnostics = await sample.Documents.GetDiagnosticsAsync(request, Ct);
        Assert.Equal(2, diagnostics.ErrorCount);
        Assert.False(diagnostics.Truncated);
        Assert.Null(Assert.Single(diagnostics.Diagnostics).Location!.LineText);
        var query = new SymbolQuery("IShape.Area");
        var references = Assert.Single(await sample.References.FindReferencesAsync(query, 1, ["invocation"], Ct, offset: 1, includeSource: false));
        Assert.True(references.TotalCount >= 2);
        Assert.Null(Assert.Single(references.References).LineText);
        var members = await sample.Navigation.GetTypeMembersAsync(new SymbolQuery("Circle"), false, new SymbolOutput("full", Limit: 1, Offset: 1), Ct);
        Assert.NotNull(Assert.Single(members.Members).Location!.LineText);
    }

    [Fact]
    public async Task BatchQuery_IsolatesMissingSymbolsAndHonorsOutputOverrides()
    {
        var sample = await GeometrySample.CreateAsync();
        var results = await sample.Navigation.BatchQueryAsync(["IShape", "UnknownName", "IShape"], new SymbolOutput("compact"), Ct);
        Assert.Equal(3, results.Count);
        Assert.NotNull(results[1].Error);
        Assert.Same(results[0], results[2]);
        var shape = Assert.Single(results[0].Matches);
        Assert.Null(shape.Documentation);
        Assert.Null(shape.Symbol.Assembly);
        Assert.Null(shape.Source);
        var full = Assert.Single(await sample.Navigation.GetSymbolInfoAsync(new SymbolQuery("IShape"), new SymbolOutput("full", IncludeDocumentation: false), Ct));
        Assert.Contains("interface IShape", Assert.Single(full.Source!), StringComparison.Ordinal);
        Assert.Null(full.Documentation);
        await Assert.ThrowsAsync<ArgumentException>(() => sample.Navigation.BatchQueryAsync(["Circle"], new SymbolOutput("invalid"), Ct));
    }
}
