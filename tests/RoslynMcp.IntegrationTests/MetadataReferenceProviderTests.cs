using RoslynMcp.Core.Workspace;

namespace RoslynMcp.IntegrationTests;

public sealed class MetadataReferenceProviderTests
{
    [Fact]
    public void TryGetReference_SkipsFilesThatAreNotManagedAssemblies()
    {
        var native = Path.Combine(Path.GetTempPath(), $"native-{Guid.NewGuid():N}.dll");
        File.WriteAllBytes(native, [0x4D, 0x5A, 0x90, 0x00, 0x03]);
        try
        {
            var provider = new CachingMetadataReferenceProvider();

            Assert.Null(provider.TryGetReference(native));
            Assert.NotNull(provider.TryGetReference(typeof(object).Assembly.Location));
        }
        finally
        {
            File.Delete(native);
        }
    }
}
