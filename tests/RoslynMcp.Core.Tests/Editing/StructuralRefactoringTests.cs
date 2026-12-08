using RoslynMcp.Core.Editing;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Editing;

public sealed class StructuralRefactoringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly CodeActionCatalog s_catalog = new();

    private static async Task<(InMemoryFileSystem Fs, WorkspaceManager Manager, SolutionChangeApplier Applier)> LoadAsync(params (string Path, string Content)[] files)
    {
        var fs = new InMemoryFileSystem().Add("App/App.csproj", TestWorkspaces.SdkProject);
        foreach (var (path, content) in files)
        {
            fs.Add("App/" + path, content);
        }

        var manager = TestWorkspaces.CreateManager(fs);
        await manager.LoadAsync(InMemoryFileSystem.PathOf("App/App.csproj"), Ct);
        return (fs, manager, new SolutionChangeApplier(manager, fs));
    }

    private const string Shop = """
        namespace App;

        public class Shop
        {
            /// <summary>Total price.</summary>
            /// <param name="quantity">How many.</param>
            /// <param name="price">Unit price.</param>
            public decimal Total(int quantity, decimal price) => quantity * price;

            public string Name { get; set; } = "";

            public static Shop Create() => new();

            private void Hidden() { }
        }

        public static class Checkout
        {
            public static decimal Run(Shop shop) => shop.Total(2, 9.5m) + shop.Total(quantity: 1, price: 3m);
        }
        """;

    [Fact]
    public async Task ChangeSignature_ReordersAddsAndUpdatesCallSitesAndDocs()
    {
        var (fs, manager, applier) = await LoadAsync(("Shop.cs", Shop));
        var service = new ChangeSignatureService(manager, new SymbolResolver(), applier);

        var result = await service.ChangeSignatureAsync(
            new SymbolQuery("Shop.Total"),
            [new SignatureParameter("price"), new SignatureParameter("quantity"), new SignatureParameter("currency", "string", DefaultValue: "\"USD\"")],
            new EditOptions(),
            Ct);

        Assert.True(result.Applied, result.Summary + string.Join("; ", result.NewErrors.Select(e => e.Message)));
        var text = fs.Read("App/Shop.cs");
        Assert.Contains("public decimal Total(decimal price, int quantity, string currency = \"USD\")", text, StringComparison.Ordinal);
        Assert.Contains("shop.Total(9.5m, 2)", text, StringComparison.Ordinal);
        Assert.Contains("shop.Total(price: 3m, quantity: 1)", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("<param name=\"price\">", StringComparison.Ordinal) < text.IndexOf("<param name=\"quantity\">", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChangeSignature_RemovingAParameter_DropsArgumentsAndDocs()
    {
        var (fs, manager, applier) = await LoadAsync(("Shop.cs", Shop));
        var service = new ChangeSignatureService(manager, new SymbolResolver(), applier);

        var result = await service.ChangeSignatureAsync(new SymbolQuery("Shop.Total"), [new SignatureParameter("quantity")], new EditOptions(Force: true), Ct);

        var text = fs.Read("App/Shop.cs");
        Assert.True(result.Applied);
        Assert.Contains("public decimal Total(int quantity)", text, StringComparison.Ordinal);
        Assert.Contains("shop.Total(2)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<param name=\"price\">", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangeSignature_NewParameterWithoutValue_IsRejected()
    {
        var (_, manager, applier) = await LoadAsync(("Shop.cs", Shop));
        var service = new ChangeSignatureService(manager, new SymbolResolver(), applier);

        await Assert.ThrowsAsync<EditRejectedException>(() =>
            service.ChangeSignatureAsync(new SymbolQuery("Shop.Total"), [new SignatureParameter("quantity"), new SignatureParameter("price"), new SignatureParameter("tax", "decimal")], new EditOptions(), Ct));
    }

    [Fact]
    public async Task ExtractInterface_CreatesFileWithPublicInstanceMembers()
    {
        var (fs, manager, applier) = await LoadAsync(("Shop.cs", Shop));
        var service = new ExtractInterfaceService(manager, new SymbolResolver(), applier, fs);

        var result = await service.ExtractInterfaceAsync(new SymbolQuery("Shop"), new ExtractInterfaceRequest(), new EditOptions(), Ct);

        Assert.True(result.Applied, result.Summary);
        var created = fs.Read("App/IShop.cs");
        Assert.Contains("public interface IShop", created, StringComparison.Ordinal);
        Assert.Contains("decimal Total(int quantity, decimal price);", created, StringComparison.Ordinal);
        Assert.Contains("/// <summary>Total price.</summary>", created, StringComparison.Ordinal);
        Assert.Contains("string Name { get; set; }", created, StringComparison.Ordinal);
        Assert.DoesNotContain("Create", created, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", created, StringComparison.Ordinal);
        Assert.Contains("public class Shop : IShop", fs.Read("App/Shop.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExtractInterface_SameFile_WithSelectedMembers()
    {
        var (fs, manager, applier) = await LoadAsync(("Shop.cs", Shop));
        var service = new ExtractInterfaceService(manager, new SymbolResolver(), applier, fs);

        var result = await service.ExtractInterfaceAsync(new SymbolQuery("Shop"), new ExtractInterfaceRequest("IPricing", ["Total"], SameFile: true), new EditOptions(), Ct);

        Assert.True(result.Applied, result.Summary);
        var text = fs.Read("App/Shop.cs");
        Assert.Contains("public interface IPricing", text, StringComparison.Ordinal);
        Assert.DoesNotContain("string Name { get; set; }\n}", text, StringComparison.Ordinal);
        Assert.Contains("public class Shop : IPricing", text, StringComparison.Ordinal);
        Assert.False(fs.FileExists(InMemoryFileSystem.PathOf("App/IPricing.cs")));
    }

    [Fact]
    public async Task FixAll_RemovesEveryUnnecessaryUsing()
    {
        var (fs, manager, applier) = await LoadAsync(
            ("A.cs", "using System.Text;\nusing System.Net;\n\nnamespace App;\n\npublic class A { }\n"),
            ("B.cs", "using System.Text;\n\nnamespace App;\n\npublic class B { }\n"));
        var service = new FixAllService(manager, s_catalog, new AnalyzerService(s_catalog), applier);

        var result = await service.FixAllAsync(new FixAllRequest("CS8019", Scope: "project", FilePath: InMemoryFileSystem.PathOf("App/A.cs")), new EditOptions(), Ct);

        Assert.True(result.Applied, result.Summary);
        Assert.Equal(2, result.Files.Count);
        Assert.DoesNotContain("using", fs.Read("App/A.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("using", fs.Read("App/B.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void FixAll_MapsUnnecessaryImportIdsToTheirFixableId()
    {
        Assert.Equal(FixAllService.RemoveUnnecessaryImportsFixableId, FixAllService.FixableId("IDE0005"));
        Assert.Equal(FixAllService.RemoveUnnecessaryImportsFixableId, FixAllService.FixableId("CS8019"));
        Assert.Equal("CA1822", FixAllService.FixableId("CA1822"));
    }
}
