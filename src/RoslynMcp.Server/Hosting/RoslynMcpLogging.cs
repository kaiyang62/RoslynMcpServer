using ModelContextProtocol;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace RoslynMcp.Server.Hosting;

/// <summary>
/// The server's only log: errors with their exceptions, written to a daily rolling file. Nothing goes to the
/// console, because stdout carries the MCP protocol and anything on stderr just distracts the agent.
/// </summary>
public static class RoslynMcpLogging
{
    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] (pid {ProcessId}) {SourceContext}: {Message:lj}{NewLine}{Exception}";

    /// <summary>The per-user application-data folder, e.g. %LOCALAPPDATA%\RoslynMcp\logs on Windows.</summary>
    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "RoslynMcp",
        "logs");

    public static Logger CreateLogger(string directory) =>
        new LoggerConfiguration()
            .MinimumLevel.Error()
            // ToolGuard throws bare McpException to report tool errors back to the agent (and logs unexpected failures
            // itself). The MCP SDK logs every exception a tool throws at Error level, so drop bare McpException errors
            // to avoid logging expected failures or double-logging unexpected ones, while keeping McpProtocolException
            // and Fatal entries.
            .Filter.ByExcluding(e => e.Level == LogEventLevel.Error && e.Exception?.GetType() == typeof(McpException))
            .Enrich.WithProperty("ProcessId", Environment.ProcessId)
            .WriteTo.File(
                Path.Combine(directory, "roslyn-mcp-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true,
                outputTemplate: OutputTemplate,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture)
            .CreateLogger();

    /// <summary>Records exceptions that escape every handler, including unobserved task exceptions.</summary>
    public static void CaptureUnhandledExceptions()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
    }
}
