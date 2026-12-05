using Microsoft.CodeAnalysis;

namespace RoslynMcp.Analyzers;

internal static class Descriptors
{
    private const string NamingCategory = "Naming";
    private const string ReliabilityCategory = "Reliability";

    public static readonly DiagnosticDescriptor AsyncMethodNameSuffix = new DiagnosticDescriptor(
        DiagnosticIds.AsyncMethodNameSuffix,
        "Asynchronous method names must end with 'Async'",
        "Method '{0}' returns an awaitable type and should be named '{0}Async'",
        NamingCategory,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor PrivateFieldNaming = new DiagnosticDescriptor(
        DiagnosticIds.PrivateFieldNaming,
        "Private fields must use _camelCase",
        "Private field '{0}' should be named using _camelCase",
        NamingCategory,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Constants and static readonly fields are exempt.");

    public static readonly DiagnosticDescriptor NoConsoleOutput = new DiagnosticDescriptor(
        DiagnosticIds.NoConsoleOutput,
        "Do not write to standard output",
        "'{0}' writes to standard output, which is the MCP stdio transport; use ILogger or Console.Error",
        ReliabilityCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NoSyncOverAsync = new DiagnosticDescriptor(
        DiagnosticIds.NoSyncOverAsync,
        "Do not block on asynchronous code",
        "'{0}' blocks the calling thread; await the task instead",
        ReliabilityCategory,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NoAsyncVoid = new DiagnosticDescriptor(
        DiagnosticIds.NoAsyncVoid,
        "Avoid async void methods",
        "Method '{0}' is async void; return Task so exceptions can be observed",
        ReliabilityCategory,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Event handlers with the (object, EventArgs) signature are exempt.");
}
