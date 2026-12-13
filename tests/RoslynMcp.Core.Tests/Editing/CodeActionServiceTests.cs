using System.Globalization;
using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Editing;

public sealed class CodeActionServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly CodeActionCatalog s_catalog = new();

    private static async Task<(InMemoryFileSystem Fs, WorkspaceManager Manager, CodeActionService Actions)> LoadAsync(params (string Path, string Content)[] files)
    {
        var fs = new InMemoryFileSystem().Add("App/App.csproj", TestWorkspaces.SdkProject);
        foreach (var (path, content) in files)
        {
            fs.Add("App/" + path, content);
        }

        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), Ct);
        return (fs, manager, new CodeActionService(manager, s_catalog, new SolutionChangeApplier(manager, fs)));
    }

    private static async Task AssertCompilesAsync(WorkspaceManager manager, InMemoryFileSystem fs)
    {
        var report = await new DocumentService(manager, fs).GetDiagnosticsAsync(new DiagnosticsRequest(MinimumSeverity: "Error"), Ct);
        Assert.True(report.ErrorCount == 0, string.Join(Environment.NewLine, report.Diagnostics.Select(d => d.Id + " " + d.Message)));
    }

    [Fact]
    public async Task Catalog_DiscoversRoslynRefactoringsAndFixes()
    {
        Assert.True(s_catalog.Refactorings.Count > 20, $"only {s_catalog.Refactorings.Count} refactorings");
        Assert.True(s_catalog.FixesFor("CS0246").Count > 0);
    }

    [Fact]
    public async Task ImplementInterface_IsOfferedAndApplied()
    {
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture; // Roslyn localizes action titles.
        var (fs, manager, actions) = await LoadAsync(("Shape.cs", """
            namespace App;

            public interface IShape { double Area(); }

            public class Square : IShape
            {
            }
            """));
        var path = InMemoryFileSystem.PathOf("App/Shape.cs");

        var offered = await actions.GetCodeActionsAsync(new CodeActionRequest(path, Line: 5, Column: 23), Ct);
        var implement = Assert.Single(offered, a => a.Title == "Implement interface");
        var result = await actions.ApplyCodeActionAsync(new CodeActionRequest(path, Line: 5, Column: 23), implement.Title, new EditOptions(), Ct);

        Assert.Equal("fix", implement.Kind);
        Assert.Equal("CS0535", implement.DiagnosticId);
        Assert.True(result.Applied);
        Assert.Contains("public double Area()", fs.Read("App/Shape.cs"), StringComparison.Ordinal);
        await AssertCompilesAsync(manager, fs);
    }

    [Fact]
    public async Task MissingUsing_IsFixed()
    {
        var (fs, manager, actions) = await LoadAsync(("Text.cs", """
            namespace App;

            public static class Text
            {
                public static string Join() => new StringBuilder().Append("a").ToString();
            }
            """));
        var request = new CodeActionRequest(InMemoryFileSystem.PathOf("App/Text.cs"), Line: 5, Column: 40);

        var offered = await actions.GetCodeActionsAsync(request, Ct);
        await actions.ApplyCodeActionAsync(request, "using System.Text;", new EditOptions(), Ct);

        Assert.Contains(offered, a => a.Title == "using System.Text;");
        Assert.StartsWith("using System.Text;", fs.Read("App/Text.cs"), StringComparison.Ordinal);
        await AssertCompilesAsync(manager, fs);
    }

    [Fact]
    public async Task ExtractMethod_OnASelection()
    {
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture; // Roslyn localizes action titles.
        var (fs, manager, actions) = await LoadAsync(("Calc.cs", """
            namespace App;

            public static class Calc
            {
                public static int Run(int a, int b)
                {
                    var sum = a + b;
                    var doubled = sum * 2;
                    return doubled;
                }
            }
            """));
        var request = new CodeActionRequest(InMemoryFileSystem.PathOf("App/Calc.cs"), Line: 7, Column: 9, EndLine: 8, EndColumn: 31);

        var offered = await actions.GetCodeActionsAsync(request, Ct);
        var extract = Assert.Single(offered, a => a.Title == "Extract method");
        var result = await actions.ApplyCodeActionAsync(request, extract.Title, new EditOptions(), Ct);

        Assert.True(result.Applied);
        Assert.Contains("NewMethod(", fs.Read("App/Calc.cs"), StringComparison.Ordinal);
        await AssertCompilesAsync(manager, fs);
    }

    [Fact]
    public async Task Apply_UnknownTitle_ListsWhatIsAvailable()
    {
        var (_, _, actions) = await LoadAsync(("A.cs", "namespace App; public class A { public int M() => 1; }"));

        var error = await Assert.ThrowsAsync<EditRejectedException>(() =>
            actions.ApplyCodeActionAsync(new CodeActionRequest(InMemoryFileSystem.PathOf("App/A.cs"), Line: 1, Column: 45), "Make everything better", new EditOptions(), Ct));

        Assert.Contains("Available", error.Message, StringComparison.Ordinal);
    }
}
