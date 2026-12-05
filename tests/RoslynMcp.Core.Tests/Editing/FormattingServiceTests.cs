using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.Editing;

public sealed class FormattingServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(InMemoryFileSystem Fs, FormattingService Formatting)> LoadAsync(string fileName, string content, string? editorConfig = null)
    {
        var fs = new InMemoryFileSystem().Add("App/App.csproj", TestWorkspaces.SdkProject).Add("App/" + fileName, content);
        if (editorConfig is not null)
        {
            fs.Add(".editorconfig", editorConfig);
        }

        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), Ct);
        return (fs, new FormattingService(manager, new SolutionChangeApplier(manager, fs)));
    }

    [Fact]
    public async Task FormatDocument_NormalisesWhitespace()
    {
        var (fs, formatting) = await LoadAsync("A.cs", "namespace App;\npublic class A{public int M( int x ){return x+1;}}\n");

        var result = await formatting.FormatDocumentAsync(InMemoryFileSystem.PathOf("App/A.cs"), new EditOptions(), Ct);

        Assert.True(result.Applied);
        Assert.Contains("return x + 1;", fs.Read("App/A.cs"), StringComparison.Ordinal);
        Assert.Contains("public int M(int x)", fs.Read("App/A.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FormatDocument_FollowsEditorConfig()
    {
        var (fs, formatting) = await LoadAsync(
            "A.cs",
            "namespace App;\npublic class A\n{\n  public int M() { return 1; }\n}\n",
            "root = true\n[*.cs]\nindent_style = tab\n");

        await formatting.FormatDocumentAsync(InMemoryFileSystem.PathOf("App/A.cs"), new EditOptions(), Ct);

        Assert.Contains("\n\tpublic int M()", fs.Read("App/A.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrganizeUsings_RemovesUnused_IncludingThoseCoveredByImplicitUsings_AndSortsSystemFirst()
    {
        var (fs, formatting) = await LoadAsync("A.cs", """
            using Alpha.Tools;
            using System.Text;
            using System.Collections.Concurrent;
            using System;

            namespace Alpha.Tools { public static class Helper { public static int One() => 1; } }

            namespace App
            {
                public class A
                {
                    public string M() => new StringBuilder().Append(Helper.One()).ToString() + String.Empty;
                }
            }
            """);

        var result = await formatting.OrganizeUsingsAsync(InMemoryFileSystem.PathOf("App/A.cs"), removeUnused: true, new EditOptions(), Ct);

        Assert.True(result.Applied);
        Assert.StartsWith("using System.Text;\nusing Alpha.Tools;\n", fs.Read("App/A.cs").ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrganizeUsings_InMultiTargetedFile_KeepsUsingsNeededByAnyFramework()
    {
        var fs = new InMemoryFileSystem()
            .Add("S/S.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks></PropertyGroup></Project>""")
            .Add("S/A.cs", """
                using System.Linq;
                using System.Text;

                namespace S
                {
                    public static class A
                    {
                #if NET8_0_OR_GREATER
                        public static int M(int[] xs) => xs.Sum();
                #else
                        public static int M(int[] xs) { var total = 0; foreach (var x in xs) { total += x; } return total; }
                #endif
                    }
                }
                """);
        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("S/S.csproj"), Ct);

        await new FormattingService(manager, new SolutionChangeApplier(manager, fs)).OrganizeUsingsAsync(InMemoryFileSystem.PathOf("S/A.cs"), removeUnused: true, new EditOptions(), Ct);

        var text = fs.Read("S/A.cs");
        Assert.Contains("using System.Linq;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("using System.Text;", text, StringComparison.Ordinal);
    }
}
