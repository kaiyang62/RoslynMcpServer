using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Editing;

public interface IFormattingService
{
    Task<EditResult> FormatDocumentAsync(string filePath, EditOptions options, CancellationToken cancellationToken);

    Task<EditResult> OrganizeUsingsAsync(string filePath, bool removeUnused, EditOptions options, CancellationToken cancellationToken);
}

/// <summary>Roslyn formatting (honouring .editorconfig) and using-directive clean-up.</summary>
public sealed class FormattingService(ISolutionProvider solutionProvider, ISolutionChangeApplier applier) : IFormattingService
{
    private const string UnnecessaryUsingId = "CS8019";

    public async Task<EditResult> FormatDocumentAsync(string filePath, EditOptions options, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var document = DocumentLocator.Get(solution, filePath);
        var formatted = await Formatter.FormatAsync(document, cancellationToken: cancellationToken).ConfigureAwait(false);
        return await applier.ApplyAsync(solution, formatted.Project.Solution, $"Formatted {Path.GetFileName(filePath)}", options, null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<EditResult> OrganizeUsingsAsync(string filePath, bool removeUnused, EditOptions options, CancellationToken cancellationToken)
    {
        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var documents = DocumentLocator.GetAll(solution, filePath);
        var document = documents[0];

        if (removeUnused)
        {
            // A using is only unnecessary if it is unnecessary for every framework the file is compiled for.
            HashSet<Microsoft.CodeAnalysis.Text.TextSpan>? unused = null;
            foreach (var variant in documents)
            {
                var model = await variant.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                var spans = model!.GetDiagnostics(cancellationToken: cancellationToken).Where(d => d.Id == UnnecessaryUsingId).Select(d => d.Location.SourceSpan).ToHashSet();
                unused = unused is null ? spans : [.. unused.Intersect(spans)];
            }

            var root = (CompilationUnitSyntax)(await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
            var toRemove = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Where(u => u.GlobalKeyword.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.None) && unused!.Any(s => u.Span.Contains(s)))
                .ToArray();
            if (toRemove.Length > 0)
            {
                var newRoot = root.RemoveNodes(toRemove, SyntaxRemoveOptions.KeepNoTrivia)!;
                if (root.Usings.Count > 0 && toRemove.Contains(root.Usings[0]))
                {
                    // The first using carries the file header (license banner, comments): keep it.
                    newRoot = newRoot.WithLeadingTrivia(root.Usings[0].GetLeadingTrivia());
                }

                document = document.WithSyntaxRoot(newRoot);
            }
        }

        var organized = await Formatter.OrganizeImportsAsync(document, cancellationToken).ConfigureAwait(false);
        return await applier.ApplyAsync(solution, organized.Project.Solution, $"Organized usings in {Path.GetFileName(filePath)}", options, null, cancellationToken).ConfigureAwait(false);
    }
}
