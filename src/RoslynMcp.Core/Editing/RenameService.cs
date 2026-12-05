using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Rename;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.Services;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Editing;

public interface IRenameService
{
    Task<EditResult> RenameAsync(SymbolQuery query, string newName, RenameOptions options, CancellationToken cancellationToken);
}

/// <summary>Semantic rename with Roslyn's <see cref="Renamer"/>: declarations, references, overrides and implementations.</summary>
public sealed class RenameService(ISolutionProvider solutionProvider, ISymbolResolver resolver, ISolutionChangeApplier applier) : IRenameService
{
    public async Task<EditResult> RenameAsync(SymbolQuery query, string newName, RenameOptions options, CancellationToken cancellationToken)
    {
        if (!SyntaxFacts.IsValidIdentifier(newName.TrimStart('@')))
        {
            throw new EditRejectedException($"'{newName}' is not a valid C# identifier.");
        }

        var solution = await solutionProvider.GetSolutionAsync(cancellationToken).ConfigureAwait(false);
        var symbol = SelectSymbol(await resolver.ResolveAsync(solution, query, cancellationToken).ConfigureAwait(false), options);
        if (!symbol.Locations.Any(l => l.IsInSource))
        {
            throw new EditRejectedException($"{symbol.ToDisplayString()} is defined in metadata ({symbol.ContainingAssembly?.Name}) and cannot be renamed.");
        }

        if (symbol.Name == newName)
        {
            throw new EditRejectedException($"{symbol.ToDisplayString()} is already named '{newName}'.");
        }

        var renamed = await Renamer.RenameSymbolAsync(
            solution,
            symbol,
            new SymbolRenameOptions(options.RenameOverloads, options.RenameInStrings, options.RenameInComments, RenameFile: false),
            newName,
            cancellationToken).ConfigureAwait(false);

        var moves = options.RenameFile ? FileMoves(symbol, newName) : new Dictionary<string, string>();
        return await applier.ApplyAsync(
            solution,
            renamed,
            $"Renamed {SymbolMapper.GetKind(symbol)} {symbol.ToDisplayString()} to {newName}",
            options.ToEditOptions(),
            moves,
            cancellationToken).ConfigureAwait(false);
    }

    private static ISymbol SelectSymbol(IReadOnlyList<ISymbol> symbols, RenameOptions options)
    {
        if (symbols.Count == 1)
        {
            return symbols[0];
        }

        var overloads = symbols.All(s => s is IMethodSymbol && s.Name == symbols[0].Name && SymbolEqualityComparer.Default.Equals(s.ContainingType, symbols[0].ContainingType));
        if (overloads && options.RenameOverloads)
        {
            return symbols[0];
        }

        var candidates = string.Join(", ", symbols.Take(8).Select(s => s.ToDisplayString()));
        throw new EditRejectedException(overloads
            ? $"'{symbols[0].Name}' has {symbols.Count} overloads ({candidates}). Pass renameOverloads=true, or name one with its parameter types."
            : $"The name matches {symbols.Count} symbols ({candidates}). Qualify it with its type, or use filePath and line.");
    }

    /// <summary>A type declared in a file of the same name gets its file renamed too, as Visual Studio does.</summary>
    private static Dictionary<string, string> FileMoves(ISymbol symbol, string newName)
    {
        var moves = new Dictionary<string, string>(PathUtilities.Comparer);
        if (symbol is not INamedTypeSymbol { ContainingType: null })
        {
            return moves;
        }

        foreach (var path in symbol.Locations.Where(l => l.IsInSource).Select(l => l.SourceTree!.FilePath).Distinct(PathUtilities.Comparer))
        {
            if (string.Equals(Path.GetFileNameWithoutExtension(path), symbol.Name, StringComparison.Ordinal))
            {
                moves[path] = Path.Combine(Path.GetDirectoryName(path)!, newName.TrimStart('@') + Path.GetExtension(path));
            }
        }

        return moves;
    }
}
