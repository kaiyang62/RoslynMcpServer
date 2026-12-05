using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Editing;

public sealed class RenameServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(InMemoryFileSystem Fs, WorkspaceManager Manager, RenameService Rename)> LoadAsync(InMemoryFileSystem fs, string root)
    {
        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf(root), Ct);
        return (fs, manager, new RenameService(manager, new SymbolResolver(), new SolutionChangeApplier(manager, fs)));
    }

    private static InMemoryFileSystem SdkProject() => new InMemoryFileSystem()
        .Add("App/App.csproj", TestWorkspaces.SdkProject)
        .Add("App/Widget.cs", """
            namespace App;

            public class Widget
            {
                public virtual string Describe() => "widget";

                public int Size(int factor) => factor;

                public int Size(int factor, int extra) => factor + extra;
            }
            """)
        .Add("App/Fancy.cs", """
            namespace App;

            public sealed class Fancy : Widget
            {
                // Describe is overridden here.
                public override string Describe() => "fancy " + base.Describe();

                public static Widget Create() => new Widget();
            }
            """);

    [Fact]
    public async Task Rename_Method_UpdatesDeclarationOverridesAndCalls()
    {
        var (fs, manager, rename) = await LoadAsync(SdkProject(), "App/App.csproj");

        var result = await rename.RenameAsync(new SymbolQuery("Widget.Describe"), "Summarize", new RenameOptions(), Ct);

        Assert.True(result.Applied);
        Assert.Contains("public virtual string Summarize()", fs.Read("App/Widget.cs"), StringComparison.Ordinal);
        Assert.Contains("public override string Summarize() => \"fancy \" + base.Summarize();", fs.Read("App/Fancy.cs"), StringComparison.Ordinal);
        Assert.Contains("// Describe is overridden here.", fs.Read("App/Fancy.cs"), StringComparison.Ordinal);
        Assert.Equal(2, result.Files.Count);
        var change = Assert.Single(result.Files.Single(f => f.FilePath.EndsWith("Widget.cs", StringComparison.Ordinal)).Changes);
        Assert.Equal((5, "public virtual string Describe() => \"widget\";", "public virtual string Summarize() => \"widget\";"), (change.StartLine, change.OldText.Trim(), change.NewText.Trim()));
        Assert.Single(await new SymbolSearchService(manager).SearchAsync("Summarize", "method", 10, Ct), s => s.ContainingType == "App.Widget");
    }

    [Fact]
    public async Task Rename_InComments_WhenRequested()
    {
        var (fs, _, rename) = await LoadAsync(SdkProject(), "App/App.csproj");

        await rename.RenameAsync(new SymbolQuery("Widget.Describe"), "Summarize", new RenameOptions(RenameInComments: true), Ct);

        Assert.Contains("// Summarize is overridden here.", fs.Read("App/Fancy.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rename_Preview_DoesNotWrite()
    {
        var (fs, _, rename) = await LoadAsync(SdkProject(), "App/App.csproj");
        var before = fs.Read("App/Widget.cs");

        var result = await rename.RenameAsync(new SymbolQuery("Widget.Describe"), "Summarize", new RenameOptions(Preview: true), Ct);

        Assert.False(result.Applied);
        Assert.Equal(2, result.Files.Count);
        Assert.Equal(before, fs.Read("App/Widget.cs"));
    }

    [Fact]
    public async Task Rename_Type_RenamesItsFileToo()
    {
        var (fs, manager, rename) = await LoadAsync(SdkProject(), "App/App.csproj");

        var result = await rename.RenameAsync(new SymbolQuery("Widget"), "Gadget", new RenameOptions(), Ct);

        Assert.True(result.Applied);
        Assert.False(fs.FileExists(InMemoryFileSystem.PathOf("App/Widget.cs")));
        Assert.Contains("public class Gadget", fs.Read("App/Gadget.cs"), StringComparison.Ordinal);
        Assert.Contains("public sealed class Fancy : Gadget", fs.Read("App/Fancy.cs"), StringComparison.Ordinal);
        Assert.Contains(result.Files, f => f.NewFilePath == InMemoryFileSystem.PathOf("App/Gadget.cs"));
        var errors = await new DocumentService(manager, fs).GetDiagnosticsAsync(new DiagnosticsRequest(MinimumSeverity: "Error"), Ct);
        Assert.Equal(0, errors.ErrorCount);
    }

    [Fact]
    public async Task Rename_TypeInLegacyProject_UpdatesCompileItem()
    {
        var fs = new InMemoryFileSystem()
            .Add("L/L.csproj", """
                <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
                  <ItemGroup>
                    <Compile Include="Models\Widget.cs" />
                    <Compile Include="Program.cs" />
                  </ItemGroup>
                </Project>
                """)
            .Add("L/Models/Widget.cs", "namespace L { public class Widget { } }")
            .Add("L/Program.cs", "namespace L { internal static class Program { private static Widget Make() { return new Widget(); } } }");
        var (_, manager, rename) = await LoadAsync(fs, "L/L.csproj");

        await rename.RenameAsync(new SymbolQuery("Widget"), "Gadget", new RenameOptions(), Ct);

        Assert.Contains("<Compile Include=\"Models\\Gadget.cs\" />", fs.Read("L/L.csproj"), StringComparison.Ordinal);
        Assert.Contains("new Gadget()", fs.Read("L/Program.cs"), StringComparison.Ordinal);
        var solution = await manager.GetSolutionAsync(Ct);
        Assert.Contains(solution.Projects.Single().Documents, d => d.Name == "Gadget.cs");
    }

    [Fact]
    public async Task Rename_ThatBreaksCompilation_IsNotAppliedUnlessForced()
    {
        var (fs, _, rename) = await LoadAsync(SdkProject(), "App/App.csproj");
        var before = fs.Read("App/Widget.cs");

        var blocked = await rename.RenameAsync(new SymbolQuery("Fancy.Create"), "Describe", new RenameOptions(), Ct);
        var forced = await rename.RenameAsync(new SymbolQuery("Fancy.Create"), "Describe", new RenameOptions(Force: true), Ct);

        Assert.False(blocked.Applied);
        Assert.NotEmpty(blocked.NewErrors);
        Assert.Equal(before, fs.Read("App/Widget.cs"));
        Assert.True(forced.Applied);
    }

    [Theory]
    [InlineData("Widget.Size", "Grow", "overload")]
    [InlineData("Widget.Describe", "not valid", "identifier")]
    [InlineData("System.String", "Text", "metadata")]
    public async Task Rename_InvalidRequests_ExplainWhy(string symbol, string newName, string expected)
    {
        var (_, _, rename) = await LoadAsync(SdkProject(), "App/App.csproj");

        var error = await Assert.ThrowsAsync<EditRejectedException>(() => rename.RenameAsync(new SymbolQuery(symbol), newName, new RenameOptions(), Ct));

        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Rename_Overloads_WhenRequested()
    {
        var (fs, _, rename) = await LoadAsync(SdkProject(), "App/App.csproj");

        await rename.RenameAsync(new SymbolQuery("Widget.Size"), "Grow", new RenameOptions(RenameOverloads: true), Ct);

        Assert.Equal(2, fs.Read("App/Widget.cs").Split("Grow(").Length - 1);
    }

    [Fact]
    public async Task Rename_InMultiTargetedProject_UpdatesCodeUnderEveryFramework()
    {
        var fs = new InMemoryFileSystem()
            .Add("S/S.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks></PropertyGroup></Project>""")
            .Add("S/Api.cs", """
                namespace S
                {
                    public static class Api
                    {
                        public static int Value() => 1;
                #if NET8_0_OR_GREATER
                        public static int Modern() => Value() + 1;
                #else
                        public static int Legacy() => Value() + 2;
                #endif
                    }
                }
                """);
        var (_, _, rename) = await LoadAsync(fs, "S/S.csproj");

        await rename.RenameAsync(new SymbolQuery("Api.Value"), "Compute", new RenameOptions(), Ct);

        var text = fs.Read("S/Api.cs");
        Assert.Equal(3, text.Split("Compute()").Length - 1);
        Assert.DoesNotContain("Value()", text, StringComparison.Ordinal);
    }
}
