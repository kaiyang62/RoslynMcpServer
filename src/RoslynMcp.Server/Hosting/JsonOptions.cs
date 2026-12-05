using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace RoslynMcp.Server.Hosting;

internal static class JsonOptions
{
    /// <summary>Compact output: camelCase, no indentation and no nulls, to keep tool results small for agents.</summary>
    public static JsonSerializerOptions Default { get; } = new(McpJsonUtilities.DefaultOptions)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}
