using Microsoft.Extensions.DependencyInjection;
using RoslynMcp.Core.Workspace;
using RoslynMcp.Server.Hosting;

namespace RoslynMcp.IntegrationTests.Infrastructure;

/// <summary>A private copy of MixedSolution with the production service graph built on top of it.</summary>
public sealed class MixedSolutionFixture : IAsyncLifetime
{
    private ServiceProvider? _services;

    public string Root { get; private set; } = string.Empty;

    public string SolutionPath => PathOf("MixedSolution.sln");

    public string PathOf(string relativePath) => Path.GetFullPath(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    public T Get<T>()
        where T : notnull => _services!.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        Root = TestAssets.CopyMixedSolution();
        _services = new ServiceCollection()
            .AddRoslynMcpCore(new RoslynMcpOptions { Solution = SolutionPath })
            .BuildServiceProvider();
        await Get<IWorkspaceManager>().LoadAsync(SolutionPath, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        TestAssets.DeleteQuietly(Root);
    }

    /// <summary>Writes a file and moves its timestamp forward so the change is seen even on coarse-grained file systems.</summary>
    public void WriteFile(string relativePath, string content)
    {
        var path = PathOf(relativePath);
        var previous = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.UtcNow;
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, (previous > DateTime.UtcNow ? previous : DateTime.UtcNow).AddSeconds(2));
    }
}
