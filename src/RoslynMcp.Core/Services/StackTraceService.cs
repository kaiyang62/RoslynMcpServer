using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using RoslynMcp.Core.Models;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Services;

public interface IStackTraceService
{
    /// <summary>Maps each "at ..." frame of a .NET stack trace to the symbol and source line in this solution.</summary>
    Task<IReadOnlyList<StackFrameInfo>> ResolveAsync(string stackTrace, CancellationToken cancellationToken);
}

/// <summary>
/// Understands compiler-generated frames: async state machines (<c>&lt;RunAsync&gt;d__0.MoveNext</c>), lambdas
/// (<c>&lt;&gt;c.&lt;Sum&gt;b__1_0</c>), local functions and display classes. Paths from another machine are
/// matched by file name.
/// </summary>
public sealed partial class StackTraceService(ISolutionProvider solutionProvider) : IStackTraceService
{
    public async Task<IReadOnlyList<StackFrameInfo>> ResolveAsync(string stackTrace, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var compilations = new List<Compilation>();
        foreach (var project in solution.Projects)
        {
            compilations.Add((await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false))!);
        }

        var frames = new List<StackFrameInfo>();
        foreach (var line in stackTrace.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var match = FrameRegex().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var method = match.Groups["method"].Value.Trim();
            var parameterCount = match.Groups["params"].Value.Trim().Length == 0 ? 0 : match.Groups["params"].Value.Split(',').Length;
            var symbol = FindSymbol(compilations, method, parameterCount);
            var location = symbol is null ? null : await LocateAsync(solution, symbol, match.Groups["file"].Value, match.Groups["line"].Value, cancellationToken).ConfigureAwait(false);
            frames.Add(new StackFrameInfo(line.Trim(), method, symbol is null ? null : SymbolMapper.ToSummary(symbol, solution), location, symbol is not null));
        }

        return frames;
    }

    private static ISymbol? FindSymbol(List<Compilation> compilations, string method, int parameterCount)
    {
        var (typeName, memberName) = Normalize(method);
        foreach (var compilation in compilations)
        {
            if (compilation.GetTypeByMetadataName(typeName) is not { } type || !type.Locations.Any(l => l.IsInSource))
            {
                continue;
            }

            var candidates = memberName switch
            {
                ".ctor" => type.InstanceConstructors.Cast<ISymbol>(),
                ".cctor" => type.StaticConstructors,
                _ when memberName.StartsWith("get_", StringComparison.Ordinal) || memberName.StartsWith("set_", StringComparison.Ordinal) => type.GetMembers(memberName[4..]),
                _ => type.GetMembers(memberName),
            };
            var list = candidates.ToList();
            return list.FirstOrDefault(c => c is IMethodSymbol m && m.Parameters.Length == parameterCount) ?? list.FirstOrDefault();
        }

        return null;
    }

    /// <summary>"Ns.Type.&lt;Run&gt;d__0.MoveNext" becomes ("Ns.Type", "Run"); "Ns.Type.&lt;&gt;c.&lt;Sum&gt;b__1_0" becomes ("Ns.Type", "Sum").</summary>
    private static (string Type, string Member) Normalize(string method)
    {
        var lastDot = method.LastIndexOf('.');
        if (method.EndsWith(".ctor", StringComparison.Ordinal) || method.EndsWith(".cctor", StringComparison.Ordinal))
        {
            lastDot = method.LastIndexOf('.', method.Length - (method.EndsWith(".cctor", StringComparison.Ordinal) ? 7 : 6));
        }

        var type = lastDot < 0 ? string.Empty : method[..lastDot];
        var member = lastDot < 0 ? method : method[(lastDot + 1)..];

        if (GeneratedNameRegex().Match(member) is { Success: true } lambda)
        {
            member = lambda.Groups["name"].Value;
        }

        var segments = type.Split('.').ToList();
        while (segments.Count > 0 && segments[^1].StartsWith('<'))
        {
            if (GeneratedNameRegex().Match(segments[^1]) is { Success: true } stateMachine && member is "MoveNext" or "SetStateMachine")
            {
                member = stateMachine.Groups["name"].Value;
            }

            segments.RemoveAt(segments.Count - 1);
        }

        return (string.Join('.', segments), member);
    }

    private static async Task<SourceLocation?> LocateAsync(Solution solution, ISymbol symbol, string file, string line, CancellationToken cancellationToken)
    {
        var declaration = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        if (declaration is null)
        {
            return null;
        }

        if (file.Length > 0 && int.TryParse(line, out var lineNumber))
        {
            var fileName = Path.GetFileName(file.Replace('\\', '/'));
            var document = DocumentLocator.Find(solution, file)
                ?? (string.Equals(Path.GetFileName(declaration.SourceTree!.FilePath), fileName, StringComparison.OrdinalIgnoreCase) ? solution.GetDocument(declaration.SourceTree) : null);
            if (document is not null)
            {
                var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                if (lineNumber >= 1 && lineNumber <= text.Lines.Count)
                {
                    var textLine = text.Lines[lineNumber - 1];
                    return new SourceLocation(document.FilePath!, lineNumber, 1, lineNumber, textLine.Span.Length + 1, textLine.ToString().Trim());
                }
            }
        }

        return SymbolMapper.ToLocation(declaration, includeLineText: true);
    }

    [GeneratedRegex(@"^\s*at (?<method>[^(]+)\((?<params>[^)]*)\)(?:\s+in\s+(?<file>.+?):line (?<line>\d+))?")]
    private static partial Regex FrameRegex();

    [GeneratedRegex(@"^<(?<name>[^>]+)>[a-z]__")]
    private static partial Regex GeneratedNameRegex();
}
