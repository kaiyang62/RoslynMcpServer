namespace RoslynMcp.Analyzers;

/// <summary>Identifiers of every rule shipped by this analyzer package.</summary>
public static class DiagnosticIds
{
    public const string AsyncMethodNameSuffix = "RMCP0001";
    public const string PrivateFieldNaming = "RMCP0002";
    public const string NoConsoleOutput = "RMCP0003";
    public const string NoSyncOverAsync = "RMCP0004";
    public const string NoAsyncVoid = "RMCP0005";
}
