using RoslynMcp.Core.Services;

namespace RoslynMcp.Core.Tests.Services;

public sealed class TypeMembersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetTypeMembers_ListsDeclaredMembersWithSignatures()
    {
        var sample = await GeometrySample.CreateAsync();

        var members = await sample.Navigation.GetTypeMembersAsync(new SymbolQuery("Circle"), includeInherited: false, Ct);

        Assert.Equal(["Area", "Circle", "Radius"], members.Members.Select(m => m.Name).Order());
        var area = members.Members.Single(m => m.Name == "Area");
        Assert.Equal(("method", "public override double Area()"), (area.Kind, area.Signature));
        Assert.NotNull(area.Location);
    }

    [Fact]
    public async Task GetTypeMembers_WithInherited_IncludesBaseMembers()
    {
        var sample = await GeometrySample.CreateAsync();

        var members = await sample.Navigation.GetTypeMembersAsync(new SymbolQuery("Circle"), includeInherited: true, Ct);

        Assert.Contains(members.Members, m => m.Name == "Describe" && m.DeclaringType == "Geometry.ShapeBase");
        Assert.DoesNotContain(members.Members, m => m.DeclaringType == "object");
    }

    [Fact]
    public async Task GetTypeMembers_OfFrameworkType_ComesFromMetadata()
    {
        var sample = await GeometrySample.CreateAsync();

        var members = await sample.Navigation.GetTypeMembersAsync(new SymbolQuery("System.Text.StringBuilder"), includeInherited: false, Ct);

        Assert.Contains(members.Members, m => m.Name == "Append");
        Assert.Contains(members.Members, m => m.Name == "Length" && m.Kind == "property");
        Assert.All(members.Members, m => Assert.Null(m.Location));
    }
}
