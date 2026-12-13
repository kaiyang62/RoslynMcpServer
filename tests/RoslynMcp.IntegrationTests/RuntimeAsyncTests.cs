using System.Reflection;
using RoslynMcp.Core.Services;
using RoslynMcp.Server.Tools;

namespace RoslynMcp.IntegrationTests;

public sealed class RuntimeAsyncTests
{
    [Theory]
    [InlineData(typeof(SymbolNavigationService), nameof(SymbolNavigationService.GetSymbolInfoAsync), typeof(SymbolQuery), typeof(SymbolOutput), typeof(CancellationToken))]
    [InlineData(typeof(SymbolNavigationService), nameof(SymbolNavigationService.BatchQueryAsync), typeof(string[]), typeof(SymbolOutput), typeof(CancellationToken))]
    [InlineData(typeof(ToolGuard), nameof(ToolGuard.RunAsync))]
    public void CompiledMethod_UsesRuntimeAsync(Type type, string name, params Type[] parameters)
    {
        var method = parameters.Length == 0 ? type.GetMethod(name) : type.GetMethod(name, parameters);

        Assert.NotNull(method);
        Assert.True(method.MethodImplementationFlags.HasFlag(MethodImplAttributes.Async));
    }
}
