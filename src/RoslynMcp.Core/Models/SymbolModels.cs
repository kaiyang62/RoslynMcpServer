namespace RoslynMcp.Core.Models;

/// <summary>A span in a source file. Lines and columns are 1-based.</summary>
public sealed record SourceLocation(string FilePath, int Line, int Column, int EndLine, int EndColumn, string? LineText = null);

public sealed record SymbolSummary(
    string Name,
    string Kind,
    string DisplayName,
    string? ContainingType,
    string? Namespace,
    string? Project,
    string? DocumentationId,
    IReadOnlyList<SourceLocation> Locations,
    bool IsFromMetadata,
    string? Assembly);

public sealed record SymbolDetails(
    SymbolSummary Symbol,
    string Accessibility,
    IReadOnlyList<string> Modifiers,
    string? Documentation,
    string? Type,
    IReadOnlyList<string> BaseTypes)
{
    public IReadOnlyList<string>? UnionCaseTypes { get; init; }

    public IReadOnlyList<string>? Source { get; init; }
}

public sealed record BatchSymbolResult(string Query, IReadOnlyList<SymbolDetails> Matches, int TotalCount, bool Truncated, string? Error = null);

public sealed record SymbolSource(SymbolSummary Symbol, string FilePath, int StartLine, int EndLine, string Text);

/// <summary>A reference to a symbol. Lines and columns are 1-based.</summary>
/// <param name="Kind">
/// How the symbol is used: read, write, readwrite (compound assignment, ++, ref), invocation, methodgroup (delegate),
/// creation (new / constructor call), type, inheritance (base list), attribute, nameof, using, documentation (cref).
/// </param>
public sealed record ClassifiedReference(string FilePath, int Line, int Column, int EndLine, int EndColumn, string? LineText, string Kind);

/// <param name="TotalCount">Every reference, before the kind filter and limit.</param>
public sealed record SymbolReferences(SymbolSummary Symbol, int TotalCount, IReadOnlyList<ClassifiedReference> References, bool Truncated)
{
    /// <summary>How many references of each kind there are, before the kind filter and limit.</summary>
    public IReadOnlyDictionary<string, int> KindCounts { get; init; } = new Dictionary<string, int>();
}

/// <param name="Caller">The member containing the call (lambdas are reported as their containing member).</param>
/// <param name="IsDirect">False when the caller invokes an override or implementation rather than the symbol itself.</param>
/// <param name="CallSites">Where the calls are.</param>
public sealed record CallerInfo(SymbolSummary Caller, bool IsDirect, IReadOnlyList<SourceLocation> CallSites);

public sealed record TypeHierarchy(
    SymbolSummary Type,
    IReadOnlyList<SymbolSummary> BaseTypes,
    IReadOnlyList<SymbolSummary> Interfaces,
    IReadOnlyList<SymbolSummary> DerivedTypes)
{
    /// <summary>Compiler-known direct descendants, distinct from the transitive solution search.</summary>
    public ClosedHierarchy? ClosedHierarchy { get; init; }
}

public sealed record ClosedHierarchy(IReadOnlyList<string> DirectDerivedTypes, bool IsComplete);

/// <param name="Name">Member name; constructors use the type name.</param>
/// <param name="Signature">C# signature with accessibility and modifiers, e.g. "public override double Area()".</param>
/// <param name="DeclaringType">The type that declares it (differs from the requested type for inherited members).</param>
/// <param name="Location">Declaration in source; null for members from referenced assemblies.</param>
public sealed record MemberInfo(string Name, string Kind, string Signature, string DeclaringType, string? Summary, SourceLocation? Location);

public sealed record TypeMembers(SymbolSummary Type, IReadOnlyList<MemberInfo> Members);

/// <param name="Raw">The original stack-frame line.</param>
/// <param name="Method">The method as written in the trace.</param>
/// <param name="Symbol">The source symbol, when the frame is in this solution.</param>
/// <param name="Location">Where the frame points: the traced line when known, otherwise the declaration.</param>
/// <param name="IsUserCode">True when the frame is in this solution's source.</param>
public sealed record StackFrameInfo(string Raw, string? Method, SymbolSummary? Symbol, SourceLocation? Location, bool IsUserCode);

public sealed record MemberComplexity(string Member, string Kind, string FilePath, int Line, int CyclomaticComplexity, int MaxNesting, int LineCount);

/// <param name="HintName">The generator's file name (e.g. "RegexGenerator.g.cs").</param>
/// <param name="Generator">The generator that produced it.</param>
/// <param name="Kind">"source generator" or "implicit usings".</param>
/// <param name="Text">The generated source; only returned when a specific hint name was requested.</param>
public sealed record GeneratedDocumentInfo(string Project, string HintName, string? Generator, string Kind, string FilePath, int LineCount, string? Text);

public sealed record GeneratedDocuments(IReadOnlyList<GeneratedDocumentInfo> Documents);

/// <param name="Symbol">The member called (outgoing) or calling (incoming).</param>
/// <param name="FilePath">Where it is declared; null for framework/NuGet members.</param>
/// <param name="CallFilePath">Where the call is: in the parent node (outgoing) or in this node (incoming).</param>
/// <param name="Note">"implementation" (reached through an interface/abstract member), "via I.M" (caller uses the interface/base member),
/// "recursive", "shown above" (already expanded elsewhere in the tree), or "external".</param>
/// <param name="Children">The next hop; empty at the depth limit.</param>
public sealed record CallGraphNode(
    string Symbol,
    string Kind,
    string? FilePath,
    int? Line,
    string? CallFilePath,
    int? CallLine,
    string? CallText,
    string? Note,
    IReadOnlyList<CallGraphNode> Children);

/// <param name="Truncated">True when maxNodes was reached; narrow the depth or start lower in the tree.</param>
public sealed record CallGraph(SymbolSummary Root, string Direction, int Depth, int NodeCount, bool Truncated, IReadOnlyList<CallGraphNode> Children);

/// <param name="DataFlowsIn">Variables read inside that were assigned before: the parameters an extracted method needs.</param>
/// <param name="DataFlowsOut">Variables written inside and read after: what an extracted method must return.</param>
/// <param name="UsesThis">True when instance members are used (an extracted method cannot be static).</param>
public sealed record DataFlowInfo(
    IReadOnlyList<string> DataFlowsIn,
    IReadOnlyList<string> DataFlowsOut,
    IReadOnlyList<string> VariablesDeclared,
    IReadOnlyList<string> ReadInside,
    IReadOnlyList<string> WrittenInside,
    IReadOnlyList<string> ReadOutside,
    IReadOnlyList<string> WrittenOutside,
    IReadOnlyList<string> AlwaysAssigned,
    IReadOnlyList<string> Captured,
    IReadOnlyList<string> CapturedInside,
    IReadOnlyList<string> UnsafeAddressTaken,
    bool UsesThis);

/// <param name="ExitPoints">Statements that jump out of the selection (return, break, continue, goto).</param>
/// <param name="EntryPoints">Labels inside the selection that are jumped to from outside.</param>
public sealed record ControlFlowInfo(bool StartPointIsReachable, bool EndPointIsReachable, IReadOnlyList<string> ExitPoints, IReadOnlyList<string> EntryPoints, int ReturnStatementCount);

/// <param name="Analyzed">What was analysed: "N statement(s)" or "expression".</param>
/// <param name="ControlFlow">Only for statements.</param>
/// <param name="Summary">One line on what extracting this selection into a method would involve.</param>
public sealed record FlowAnalysis(string FilePath, int StartLine, int EndLine, string Analyzed, DataFlowInfo? DataFlow, ControlFlowInfo? ControlFlow, string Summary);
