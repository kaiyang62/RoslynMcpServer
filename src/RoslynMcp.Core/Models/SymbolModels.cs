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
    IReadOnlyList<string> BaseTypes);

public sealed record SymbolSource(SymbolSummary Symbol, string FilePath, int StartLine, int EndLine, string Text);

public sealed record SymbolReferences(SymbolSummary Symbol, int TotalCount, IReadOnlyList<SourceLocation> References, bool Truncated);

/// <param name="Caller">The member containing the call (lambdas are reported as their containing member).</param>
/// <param name="IsDirect">False when the caller invokes an override or implementation rather than the symbol itself.</param>
/// <param name="CallSites">Where the calls are.</param>
public sealed record CallerInfo(SymbolSummary Caller, bool IsDirect, IReadOnlyList<SourceLocation> CallSites);

public sealed record TypeHierarchy(
    SymbolSummary Type,
    IReadOnlyList<SymbolSummary> BaseTypes,
    IReadOnlyList<SymbolSummary> Interfaces,
    IReadOnlyList<SymbolSummary> DerivedTypes);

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
