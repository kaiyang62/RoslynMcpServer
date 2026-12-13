using ModelContextProtocol.Client;
using RoslynMcp.IntegrationTests.Infrastructure;

namespace RoslynMcp.IntegrationTests;

public sealed class ReadOnlyServerTests
{
    [Fact]
    public async Task ReadOnlyOption_HidesEditingTools()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = TestAssets.CopyMixedSolution();
        try
        {
            var transport = new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "roslyn-mcp",
                Command = "dotnet",
                Arguments = [TestAssets.ServerAssemblyPath, "--solution", Path.Combine(root, "MixedSolution.sln"), "--readOnly", "true"],
            });
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);

            var tools = await client.ListToolsAsync(cancellationToken: ct);

            Assert.DoesNotContain(tools, t => t.Name is "rename_symbol" or "get_code_actions" or "apply_code_action" or "format_document" or "organize_usings"
                or "fix_all" or "change_signature" or "extract_interface");
            Assert.Contains(tools, t => t.Name == "find_references");
            Assert.Contains(tools, t => t.Name == "validate_changes");
            Assert.Contains(tools, t => t.Name == "batch_query");
            Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
        }
        finally
        {
            TestAssets.DeleteQuietly(root);
        }
    }
}
