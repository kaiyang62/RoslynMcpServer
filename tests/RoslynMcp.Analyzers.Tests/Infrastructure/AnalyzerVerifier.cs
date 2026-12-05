using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace RoslynMcp.Analyzers.Tests.Infrastructure;

/// <summary>
/// Runs an analyzer fully in memory. Expected diagnostics are marked in the source with [| and |].
/// </summary>
internal static partial class AnalyzerVerifier<TAnalyzer>
    where TAnalyzer : DiagnosticAnalyzer, new()
{
    private static readonly ImmutableArray<MetadataReference> s_references =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();

    public static async Task VerifyAsync(string markup, string diagnosticId, OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary)
    {
        var (source, expectedSpans) = ParseMarkup(markup);
        var actual = await GetDiagnosticsAsync(source, outputKind);

        var actualSpans = actual
            .Where(d => d.Id == diagnosticId)
            .Select(d => d.Location.SourceSpan)
            .OrderBy(s => s.Start)
            .ToArray();

        Assert.Equal(expectedSpans, actualSpans);
        Assert.All(actual, d => Assert.Equal(diagnosticId, d.Id));
    }

    public static async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(string source, OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            [tree],
            s_references,
            new CSharpCompilationOptions(outputKind, nullableContextOptions: NullableContextOptions.Enable));

        var compilerErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(compilerErrors.Length == 0, "Test source does not compile: " + string.Join(Environment.NewLine, compilerErrors.Select(e => e.ToString())));

        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new TAnalyzer());
        var withAnalyzers = compilation.WithAnalyzers(analyzers);
        return await withAnalyzers.GetAnalyzerDiagnosticsAsync();
    }

    private static (string Source, TextSpan[] Spans) ParseMarkup(string markup)
    {
        var spans = new List<TextSpan>();
        var builder = new System.Text.StringBuilder();
        var index = 0;
        foreach (Match match in MarkerRegex().Matches(markup))
        {
            builder.Append(markup, index, match.Index - index);
            var start = builder.Length;
            builder.Append(match.Groups["body"].Value);
            spans.Add(TextSpan.FromBounds(start, builder.Length));
            index = match.Index + match.Length;
        }

        builder.Append(markup, index, markup.Length - index);
        return (builder.ToString(), spans.ToArray());
    }

    [GeneratedRegex(@"\[\|(?<body>.*?)\|\]", RegexOptions.Singleline)]
    private static partial Regex MarkerRegex();
}
