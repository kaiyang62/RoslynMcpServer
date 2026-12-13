using System.Reflection;
using RoslynMcp.Core.Services;
using RoslynMcp.Server.Tools;

namespace RoslynMcp.IntegrationTests;

public sealed class RuntimeAsyncTests
{
    [Theory]
    [InlineData(typeof(SymbolNavigationService), nameof(SymbolNavigationService.GetSymbolInfoAsync))]
    [InlineData(typeof(ToolGuard), nameof(ToolGuard.RunAsync))]
    public void CompiledMethod_UsesRuntimeAsync(Type type, string name)
    {
        var method = type.GetMethod(name)!;

        Assert.True(method.MethodImplementationFlags.HasFlag(MethodImplAttributes.Async));
    }
}
