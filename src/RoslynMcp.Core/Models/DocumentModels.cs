namespace RoslynMcp.Core.Models;

public sealed record OutlineNode(string Kind, string Name, string? Signature, int StartLine, int EndLine, IReadOnlyList<OutlineNode> Children);

public sealed record DocumentOutline(string FilePath, IReadOnlyList<OutlineNode> Nodes);

/// <param name="Id">Diagnostic ID such as CS0103.</param>
/// <param name="Severity">Error, Warning, Info or Hidden.</param>
/// <param name="Message">The diagnostic message.</param>
/// <param name="Location">Where it is, when it is in source.</param>
/// <param name="Projects">The projects reporting it; for a multi-targeted project this names the frameworks, e.g. "Lib(net48)".</param>
public sealed record DiagnosticInfo(string Id, string Severity, string Message, SourceLocation? Location, IReadOnlyList<string> Projects);

public sealed record DiagnosticsReport(int ErrorCount, int WarningCount, int TotalCount, IReadOnlyList<DiagnosticInfo> Diagnostics, bool Truncated);
