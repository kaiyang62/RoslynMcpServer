using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using RoslynMcp.IntegrationTests.Infrastructure;

namespace RoslynMcp.IntegrationTests;

/// <summary>Starts the real server executable and talks to it over stdio, exactly as an agent would.</summary>
public sealed class McpServerEndToEndTests : IAsyncLifetime
{
    private string _root = string.Empty;
    private McpClient? _client;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private McpClient Client => _client!;

    public async ValueTask InitializeAsync()
    {
        _root = TestAssets.CopyMixedSolution();
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "roslyn-mcp",
            Command = "dotnet",
            Arguments = [TestAssets.ServerAssemblyPath, "--solution", Path.Combine(_root, "MixedSolution.sln")],
            WorkingDirectory = _root,
        });
        _client = await McpClient.CreateAsync(transport, cancellationToken: Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }

        TestAssets.DeleteQuietly(_root);
    }

    [Fact]
    public async Task Server_AdvertisesAllToolsAndInstructions()
    {
        var tools = await Client.ListToolsAsync(cancellationToken: Ct);

        Assert.Equal(
            [
                "analyze_flow", "apply_code_action", "change_signature", "extract_interface", "find_callers", "find_implementations",
                "find_references", "find_unused_symbols", "fix_all", "format_document", "get_call_graph", "get_code_actions",
                "get_complexity_metrics", "get_diagnostics", "get_document_outline", "get_generated_code", "get_symbol_info",
                "get_symbol_source", "get_type_hierarchy", "get_type_members", "get_workspace_info", "go_to_definition", "load_solution",
                "organize_usings", "refresh_workspace", "rename_symbol", "resolve_stack_trace", "search_symbols",
            ],
            tools.Select(t => t.Name).Order());
        string[] writers = ["apply_code_action", "change_signature", "extract_interface", "fix_all", "format_document", "organize_usings", "rename_symbol"];
        Assert.All(tools, t => Assert.Equal(!writers.Contains(t.Name), t.ProtocolTool.Annotations?.ReadOnlyHint));
        Assert.Contains("search_symbols", Client.ServerInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindReferences_OverStdio_ReturnsLegacyCallSites()
    {
        var result = await CallAsync("find_references", new() { ["symbolName"] = "Calculator.Add" });

        Assert.NotEqual(true, result.IsError);
        var text = Text(result);
        Assert.Contains("Program.cs", text, StringComparison.Ordinal);
        Assert.Contains("ReportBuilder.cs", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetDiagnostics_OverStdio_ReportsNoErrors()
    {
        var result = await CallAsync("get_diagnostics", new() { ["minimumSeverity"] = "Error" });

        Assert.Contains("\"errorCount\":0", Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownSymbol_ReturnsReadableToolError()
    {
        var result = await CallAsync("get_symbol_info", new() { ["symbolName"] = "Calculatr" });

        Assert.True(result.IsError);
        Assert.Contains("Did you mean", Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenameSymbol_OverStdio_WritesFilesAndLaterQueriesSeeTheNewName()
    {
        var result = await CallAsync("rename_symbol", new() { ["symbolName"] = "Calculator.Multiply", ["newName"] = "Times" });
        var references = await CallAsync("find_references", new() { ["symbolName"] = "Calculator.Times" });

        Assert.NotEqual(true, result.IsError);
        Assert.Contains("\"applied\":true", Text(result), StringComparison.Ordinal);
        Assert.Contains("calculator.Times(2, 3)", await File.ReadAllTextAsync(Path.Combine(_root, "legacy", "Legacy.App", "Program.cs"), Ct), StringComparison.Ordinal);
        Assert.Contains("Program.cs", Text(references), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetCodeActions_OverStdio_ListsRefactorings()
    {
        var result = await CallAsync("get_code_actions", new()
        {
            ["filePath"] = Path.Combine(_root, "legacy", "Legacy.Lib", "Calculator.cs"),
            ["line"] = 11,
            ["column"] = 13,
        });

        Assert.NotEqual(true, result.IsError);
        Assert.Contains("\"kind\":\"refactoring\"", Text(result), StringComparison.Ordinal);
    }

    private Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?> arguments) =>
        Client.CallToolAsync(tool, arguments, cancellationToken: Ct).AsTask();

    private static string Text(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
}
