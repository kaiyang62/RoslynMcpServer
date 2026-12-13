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
                "analyze_flow", "analyze_impact", "apply_code_action", "batch_query", "change_signature", "extract_interface", "find_callers", "find_implementations",
                "find_references", "find_tests", "find_unused_symbols", "fix_all", "format_document", "get_call_graph", "get_code_actions",
                "get_complexity_metrics", "get_diagnostics", "get_document_outline", "get_generated_code", "get_project_dependencies", "get_semantic_context", "get_symbol_info",
                "get_symbol_source", "get_type_hierarchy", "get_type_members", "get_workspace_info", "go_to_definition", "load_solution",
                "organize_usings", "refresh_workspace", "rename_symbol", "resolve_stack_trace", "search_symbols", "validate_changes",
            ],
            tools.Select(t => t.Name).Order());
        string[] writers = ["apply_code_action", "change_signature", "extract_interface", "fix_all", "format_document", "organize_usings", "rename_symbol"];
        Assert.All(tools, t => Assert.Equal(!writers.Contains(t.Name), t.ProtocolTool.Annotations?.ReadOnlyHint));
        Assert.Contains("search_symbols", Client.ServerInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PlanningTools_OverStdio_InspectAndValidateWithoutWriting()
    {
        var file = Path.Combine(_root, "legacy", "Legacy.Lib", "Calculator.cs");
        var original = await File.ReadAllTextAsync(file, Ct);
        var info = Text(await CallAsync("batch_query", new()
        {
            ["symbols"] = new[] { "Calculator.Add", "DoesNotExist", "Calculator.Multiply" },
            ["detailLevel"] = "compact",
        }));
        Assert.Contains("Calculator.Add", info, StringComparison.Ordinal);
        Assert.Contains("\"error\"", info, StringComparison.Ordinal);
        Assert.Contains("Calculator.Multiply", info, StringComparison.Ordinal);
        Assert.DoesNotContain("\"assembly\"", info, StringComparison.Ordinal);
        var graph = Text(await CallAsync("get_project_dependencies", new() { ["projectName"] = "Legacy.Lib" }));
        Assert.Contains("Modern.Shared(netstandard2.0)", graph, StringComparison.Ordinal);
        Assert.Contains("Legacy.App", graph, StringComparison.Ordinal);
        var context = Text(await CallAsync("get_semantic_context", new() { ["filePath"] = file, ["line"] = 11, ["column"] = 20 }));
        Assert.Contains("\"kind\":\"parameter\"", context, StringComparison.Ordinal);
        var impact = Text(await CallAsync("analyze_impact", new() { ["symbolName"] = "Calculator.Add", ["changeKind"] = "delete" }));
        Assert.Contains("Legacy.App", impact, StringComparison.Ordinal);
        Assert.Contains("\"riskLevel\":\"high\"", impact, StringComparison.Ordinal);
        var tests = Text(await CallAsync("find_tests", new() { ["symbolName"] = "Calculator.Add" }));
        Assert.Contains("\"tests\":[]", tests, StringComparison.Ordinal);

        var result = Text(await CallAsync("validate_changes", new()
        {
            ["changes"] = new[] { new { filePath = file, newText = original.Replace("return a + b;", "return missing;", StringComparison.Ordinal) } },
        }));
        Assert.Contains("\"valid\":false", result, StringComparison.Ordinal);
        Assert.Contains("CS0103", result, StringComparison.Ordinal);
        Assert.Equal(original, await File.ReadAllTextAsync(file, Ct));
        Assert.Contains("\"errorCount\":0", Text(await CallAsync("get_diagnostics", new())), StringComparison.Ordinal);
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
    public async Task Net11_OverStdio_ReportsCompilerSettingsAndCSharp15Types()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "Net11")).FullName;
        var project = Path.Combine(directory, "Net11.csproj");
        var source = Path.Combine(directory, "Results.cs");
        await File.WriteAllTextAsync(project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <Features>$(Features);runtime-async=on</Features>
              </PropertyGroup>
            </Project>
            """, Ct);
        await File.WriteAllTextAsync(source, """
            namespace Example;
            public closed record State;
            public record Pending : State;
            public record Queued : Pending;
            public record Done : State;
            public union Result(State, string);
            public static class TextExtensions
            {
                extension(string text)
                {
                    public char this[long index] => text[(int)index];
                }
            }
            """, Ct);

        var workspace = Text(await CallAsync("load_solution", new() { ["path"] = project }));
        Assert.Contains("\"languageVersion\":\"15.0\"", workspace, StringComparison.Ordinal);
        Assert.Contains("\"runtimeAsync\":\"on\"", workspace, StringComparison.Ordinal);
        var diagnostics = Text(await CallAsync("get_diagnostics", new() { ["minimumSeverity"] = "Error" }));
        Assert.Contains("\"errorCount\":0", diagnostics, StringComparison.Ordinal);

        var search = Text(await CallAsync("search_symbols", new() { ["query"] = "Result", ["kind"] = "union" }));
        Assert.Contains("\"kind\":\"union\"", search, StringComparison.Ordinal);
        var union = Text(await CallAsync("get_symbol_info", new() { ["symbolName"] = "Example.Result" }));
        Assert.Contains("\"unionCaseTypes\":[\"Example.State\",\"string\"]", union, StringComparison.Ordinal);
        var state = Text(await CallAsync("get_symbol_info", new() { ["symbolName"] = "Example.State" }));
        Assert.Contains("\"modifiers\":[\"closed\"]", state, StringComparison.Ordinal);
        var hierarchy = Text(await CallAsync("get_type_hierarchy", new() { ["symbolName"] = "Example.State" }));
        Assert.Contains("Example.Queued", hierarchy, StringComparison.Ordinal);
        Assert.Contains("\"directDerivedTypes\":[\"Example.Done\",\"Example.Pending\"]", hierarchy, StringComparison.Ordinal);
        Assert.Contains("\"isComplete\":true", hierarchy, StringComparison.Ordinal);
        var outline = Text(await CallAsync("get_document_outline", new() { ["filePath"] = source }));
        Assert.Contains("\"name\":\"extension(string text)\"", outline, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"indexer\"", outline, StringComparison.Ordinal);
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
