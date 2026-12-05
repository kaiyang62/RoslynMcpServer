using Microsoft.CodeAnalysis;

namespace RoslynMcp.Analyzers;

internal static class SymbolExtensions
{
    private static readonly string[] s_awaitableTypeNames =
    {
        "System.Threading.Tasks.Task",
        "System.Threading.Tasks.Task`1",
        "System.Threading.Tasks.ValueTask",
        "System.Threading.Tasks.ValueTask`1",
    };

    public static bool IsAwaitableTaskType(this ITypeSymbol? type, Compilation compilation)
    {
        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        var original = named.OriginalDefinition;
        foreach (var name in s_awaitableTypeNames)
        {
            var candidate = compilation.GetTypeByMetadataName(name);
            if (candidate != null && SymbolEqualityComparer.Default.Equals(original, candidate))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsEventHandlerSignature(this IMethodSymbol method, Compilation compilation)
    {
        var eventArgs = compilation.GetTypeByMetadataName("System.EventArgs");
        return method.Parameters.Length == 2
            && method.Parameters[0].Type.SpecialType == SpecialType.System_Object
            && eventArgs != null
            && method.Parameters[1].Type.InheritsFromOrEquals(eventArgs);
    }

    private static bool InheritsFromOrEquals(this ITypeSymbol type, ITypeSymbol baseType)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
            {
                return true;
            }
        }

        return false;
    }
}
