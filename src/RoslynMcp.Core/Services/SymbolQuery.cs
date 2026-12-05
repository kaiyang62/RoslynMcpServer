namespace RoslynMcp.Core.Services;

/// <summary>
/// Identifies symbols either by name or by position. A name can be simple ("Circle"), qualified
/// ("Shapes.Circle.Area"), include parameter types ("Area(double)"), or be a documentation ID
/// ("M:Shapes.Circle.Area"). A position is a file and 1-based line, with an optional column; without
/// a column the symbol name, or else the first declaration on the line, is used.
/// </summary>
public sealed record SymbolQuery(string? SymbolName = null, string? FilePath = null, int? Line = null, int? Column = null)
{
    public bool HasPosition => FilePath is not null && Line is not null;

    public override string ToString() =>
        HasPosition ? $"{SymbolName} at {FilePath}:{Line}{(Column is null ? string.Empty : ":" + Column)}".Trim() : SymbolName ?? "(empty)";
}

public sealed class SymbolNotFoundException : RoslynMcpException
{
    public SymbolNotFoundException()
    {
    }

    public SymbolNotFoundException(string message)
        : base(message)
    {
    }

    public SymbolNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
