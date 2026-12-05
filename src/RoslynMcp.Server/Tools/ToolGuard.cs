using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using RoslynMcp.Core;

namespace RoslynMcp.Server.Tools;

/// <summary>
/// Expected failures (unknown symbol, bad path, nothing loaded) become MCP errors the agent can act on and are not
/// logged. Unexpected exceptions are logged with their stack trace and reported to the agent as a tool error.
/// </summary>
internal static partial class ToolGuard
{
    public static async Task<T> RunAsync<T>(ILogger logger, Func<Task<T>> action, [CallerMemberName] string tool = "")
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            throw new McpException(ex.Message, ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not McpException)
        {
            LogToolFailed(logger, ex, tool);
            throw new McpException($"Unexpected error in {tool}: {ex.Message} (details are in the server log).", ex);
        }
    }

    private static bool IsExpected(Exception ex) =>
        ex is RoslynMcpException or ArgumentException or FileNotFoundException or DirectoryNotFoundException or InvalidDataException or System.Xml.XmlException;

    [LoggerMessage(Level = LogLevel.Error, Message = "Tool {Tool} failed")]
    private static partial void LogToolFailed(ILogger logger, Exception exception, string tool);
}
