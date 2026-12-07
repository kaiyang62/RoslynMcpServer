using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using RoslynMcp.Core.Services;
using RoslynMcp.IntegrationTests.Infrastructure;
using RoslynMcp.Server.Hosting;
using RoslynMcp.Server.Tools;

namespace RoslynMcp.IntegrationTests;

public sealed class LoggingTests : IDisposable
{
    private readonly string _logDirectory = Path.Combine(Path.GetTempPath(), "roslyn-mcp-logs", Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestAssets.DeleteQuietly(_logDirectory);

    private string ReadLog() =>
        Directory.Exists(_logDirectory)
            ? string.Concat(Directory.EnumerateFiles(_logDirectory, "roslyn-mcp-*.log").Select(File.ReadAllText))
            : string.Empty;

    [Fact]
    public void FileLogger_KeepsErrorsWithTheirExceptions_AndDropsEverythingElse()
    {
        using (var logger = RoslynMcpLogging.CreateLogger(_logDirectory))
        {
            logger.Information("routine message");
            logger.Warning("warning message");
            logger.Error(new InvalidOperationException("kaboom"), "Tool {Tool} failed", "find_references");
        }

        var log = ReadLog();
        Assert.Contains("Tool find_references failed", log, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException: kaboom", log, StringComparison.Ordinal);
        Assert.DoesNotContain("routine message", log, StringComparison.Ordinal);
        Assert.DoesNotContain("warning message", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolGuard_UnexpectedException_IsLogged_AndReturnedToTheAgentAsAToolError()
    {
        var logger = new RecordingLogger();

        var error = await Assert.ThrowsAsync<McpException>(() =>
            ToolGuard.RunAsync<int>(logger, () => throw new InvalidOperationException("kaboom"), "find_references"));

        Assert.Contains("kaboom", error.Message, StringComparison.Ordinal);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    }

    [Fact]
    public async Task ToolGuard_ExpectedError_IsNotLogged()
    {
        var logger = new RecordingLogger();

        await Assert.ThrowsAsync<McpException>(() =>
            ToolGuard.RunAsync<int>(logger, () => throw new SymbolNotFoundException("No symbol named 'X'."), "get_symbol_info"));

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void FileLogger_DropsBareMcpExceptionErrors_ButKeepsProtocolAndFatalErrors()
    {
        using (var logger = RoslynMcpLogging.CreateLogger(_logDirectory))
        {
            logger.Error(new McpException("No symbol named 'Calculatr' was found."), "Tool threw");
            logger.Error(new McpProtocolException("malformed request"), "Protocol error");
            logger.Fatal(new McpException("startup failure"), "Server crashed");
        }

        var log = ReadLog();
        Assert.DoesNotContain("Calculatr", log, StringComparison.Ordinal);
        Assert.Contains("malformed request", log, StringComparison.Ordinal);
        Assert.Contains("startup failure", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Server_WritesNothingToStandardError()
    {
        var root = TestAssets.CopyMixedSolution();
        var stderr = new List<string>();
        try
        {
            var transport = new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "roslyn-mcp",
                Command = "dotnet",
                Arguments = [TestAssets.ServerAssemblyPath, "--solution", Path.Combine(root, "MixedSolution.sln"), "--logDirectory", _logDirectory],
                StandardErrorLines = line => { lock (stderr) { stderr.Add(line); } },
            });
            await using (var client = await McpClient.CreateAsync(transport, cancellationToken: Ct))
            {
                await client.ListToolsAsync(cancellationToken: Ct);
                await client.CallToolAsync("find_references", new Dictionary<string, object?> { ["symbolName"] = "Calculator.Add" }, cancellationToken: Ct);
                var missing = await client.CallToolAsync("get_symbol_info", new Dictionary<string, object?> { ["symbolName"] = "NoSuchSymbol" }, cancellationToken: Ct);
                Assert.True(missing.IsError);
            }

            lock (stderr)
            {
                Assert.Empty(stderr);
            }

            Assert.Equal(string.Empty, ReadLog());
        }
        finally
        {
            TestAssets.DeleteQuietly(root);
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, exception, formatter(state, exception)));
    }
}
