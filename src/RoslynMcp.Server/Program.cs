using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RoslynMcp.Server.Hosting;
using RoslynMcp.Server.Tools;
using Serilog;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args });
builder.Configuration.AddEnvironmentVariables("ROSLYN_MCP_");
var options = builder.Configuration.Get<RoslynMcpOptions>() ?? new RoslynMcpOptions();

Log.Logger = RoslynMcpLogging.CreateLogger(options.LogDirectory ?? RoslynMcpLogging.DefaultDirectory);
RoslynMcpLogging.CaptureUnhandledExceptions();
try
{
    // No console logging: stdout carries the MCP protocol and stderr output only confuses agents.
    builder.Logging.ClearProviders();
    builder.Services.AddSerilog();

    builder.Services.AddRoslynMcpCore(options);

    // Typed as IEnumerable<Type> on purpose: a list would bind to the WithTools<T>(T instance) overload and register nothing.
    IEnumerable<Type> toolTypes = ToolCatalog.For(options);
    builder.Services
        .AddMcpServer(server =>
        {
            server.ServerInfo = new() { Name = "roslyn-mcp", Version = typeof(WorkspaceTools).Assembly.GetName().Version?.ToString() ?? "1.0.0" };
            server.ServerInstructions = ServerInstructions.Text;
        })
        .WithStdioServerTransport()
        .WithTools(toolTypes, JsonOptions.Default);

    await builder.Build().RunAsync().ConfigureAwait(false);
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "The server stopped because of an unhandled exception");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync().ConfigureAwait(false);
}
