using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.Services;

public sealed class DocumentServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetOutline_ReturnsNestedTypesAndMembersWithLines()
    {
        var sample = await GeometrySample.CreateAsync();

        var outline = await sample.Documents.GetOutlineAsync(GeometrySample.ShapesPath, Ct);

        var ns = Assert.Single(outline.Nodes);
        Assert.Equal(("namespace", "Geometry"), (ns.Kind, ns.Name));
        Assert.Equal(["IShape", "ShapeBase", "Circle", "Square"], ns.Children.Select(c => c.Name));
        var circle = ns.Children[2];
        Assert.Equal(("class", 16, 21), (circle.Kind, circle.StartLine, circle.EndLine));
        Assert.Equal(["Radius", "Area"], circle.Children.Select(c => c.Name));
        Assert.Equal("public override double Area()", circle.Children[1].Signature);
    }

    [Fact]
    public async Task GetDiagnostics_ForFile_ReturnsOnlyThatFilesProblems()
    {
        var sample = await GeometrySample.CreateAsync(("Broken.cs", """
            namespace Geometry;
            public class Broken
            {
                public int Count() => "not a number";
            }
            """));
        var brokenPath = InMemoryFileSystem.PathOf("App/Broken.cs");

        var report = await sample.Documents.GetDiagnosticsAsync(new DiagnosticsRequest(FilePath: brokenPath), Ct);
        var clean = await sample.Documents.GetDiagnosticsAsync(new DiagnosticsRequest(FilePath: GeometrySample.ShapesPath), Ct);

        var error = Assert.Single(report.Diagnostics);
        Assert.Equal(("CS0029", "Error", 4), (error.Id, error.Severity, error.Location!.Line));
        Assert.Equal(1, report.ErrorCount);
        Assert.Empty(clean.Diagnostics);
    }

    [Fact]
    public async Task GetDiagnostics_ForProject_SeesEditsWithoutReload()
    {
        var fs = new InMemoryFileSystem()
            .Add("App/App.csproj", TestWorkspaces.SdkProject)
            .Add("App/A.cs", "namespace App; public class A { }");
        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), Ct);
        var documents = new DocumentService(manager, fs);

        var before = await documents.GetDiagnosticsAsync(new DiagnosticsRequest(ProjectName: "App"), Ct);
        fs.Add("App/A.cs", "namespace App; public class A { void M() { undefined(); } }");
        var after = await documents.GetDiagnosticsAsync(new DiagnosticsRequest(ProjectName: "App"), Ct);

        Assert.Equal(0, before.ErrorCount);
        Assert.Equal("CS0103", Assert.Single(after.Diagnostics).Id);
    }

    [Fact]
    public async Task GetOutline_ForFileOutsideSolution_ParsesFromDisk()
    {
        var fs = new InMemoryFileSystem()
            .Add("App/App.csproj", TestWorkspaces.SdkProject)
            .Add("Loose/Script.cs", "class Loose { void Run() { } }");
        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), Ct);

        var outline = await new DocumentService(manager, fs).GetOutlineAsync(InMemoryFileSystem.PathOf("Loose/Script.cs"), Ct);

        Assert.Equal("Loose", Assert.Single(outline.Nodes).Name);
    }
}
