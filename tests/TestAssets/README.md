# Test assets

Sample solutions read by `RoslynMcp.IntegrationTests`. They are never built; the tests copy them to a
temporary folder and load them with the MCP server's project loader.

The integration fixtures compile third-party DLLs using .NET Framework reference assemblies. Install a .NET
Framework targeting pack, Mono reference assemblies, or restore a `Microsoft.NETFramework.ReferenceAssemblies.net4xx`
package into the NuGet cache. If none are available, fixture setup fails instead of producing incompatible DLLs.

`MixedSolution` covers:

| Project | Style | Framework | Notes |
|---|---|---|---|
| `src/Modern.Core` | SDK | net8.0 | implicit usings, nullable, records, a `[GeneratedRegex]` source generator |
| `src/Modern.App` | SDK | net8.0 | `ProjectReference` to Modern.Core |
| `src/Modern.Shared` | SDK | netstandard2.0;net8.0 | multi-targeting, `#if NET8_0_OR_GREATER` |
| `legacy/Legacy.Lib` | non-SDK | v4.7.2 | explicit `Compile` items, `Debug\|AnyCPU` defines, `ProjectReference` to an SDK project |
| `legacy/Legacy.App` | non-SDK | v4.8 | references Legacy.Lib, Legacy.Utils and ThirdParty **by HintPath DLL** |
| `legacy/Legacy.Utils` | non-SDK | v4.6.1 | not in the solution; found through Legacy.App's HintPath |

`lib/ThirdParty.dll` is compiled by the test fixture so no binaries are committed.

`MultiRepo` covers several solutions referencing each other:

| Project | Notes |
|---|---|
| `RepoA/AppA` (RepoA.sln, legacy v4.8) | `ProjectReference` into RepoB; `SharedLib.dll` from the shared `Drops` folder; `$(SolutionDir)packages\Vendor...` |
| `RepoB/Core` (RepoB.slnx, SDK netstandard2.0) | referenced across repositories |
| `RepoB/Shared/Shared.Library.csproj` (legacy) | builds `SharedLib.dll` (assembly name differs from the file name) |

`RepoA/packages/Vendor.1.0.0/lib/net45/Vendor.dll` is compiled by the test fixture.
