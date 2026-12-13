# Architecture and development

## Why no MSBuild?

`MSBuildWorkspace` runs a design-time build: slow on large solutions, and it needs a matching MSBuild/Visual Studio,
which .NET Framework projects on macOS/Linux usually lack. RoslynMcp instead reads the project XML itself and builds an
in-memory Roslyn `AdhocWorkspace`:

| Concern | How it is handled |
|---|---|
| Solution files | `.sln`, `.slnx`, `.slnf`, or a single `.csproj`; several at once, each project loaded once |
| Properties & conditions | Lightweight evaluator: `$(Prop)`, string instance functions (`$(Name.EndsWith('Tests'))`, `Replace`, `Substring`, ...), `==`/`!=`/`<`/`>`, `and`/`or`/`!`, `Exists()`, `Choose/When`, `Configuration=Debug` by default |
| `$(SolutionDir)` | The folder of the loaded solution listing the project, else the nearest folder above it containing a solution |
| Imports | Nearest `Directory.Build.props/.targets`, `Directory.Packages.props` (CPM) and local `<Import>`s |
| Multi-targeting | Every framework of `<TargetFrameworks>` is evaluated as an MSBuild inner build and analysed as its own project, named `Lib(net8.0)`; consumers reference the best-matching framework |
| SDK projects | Implicit `**/*.cs` globbing minus `bin/`, `obj/` and hidden folders; `Compile Remove/Include`; implicit & explicit global usings; generated AssemblyInfo attributes incl. `InternalsVisibleTo` items; test projects compile as libraries (the test SDK generates `Main`) |
| Legacy projects | Only the explicit `<Compile Include>` items; `TargetFrameworkVersion`; `DefineConstants` from `'$(Configuration)\|$(Platform)'` groups |
| DLL reference → project | A `Reference` whose assembly name matches a loaded project becomes a project reference (the nearest one when several match). Projects outside the loaded solutions are found by walking up from the HintPath (`..\Utils\bin\Release\Utils.dll` → `..\Utils\Utils.csproj`), then through the search-roots index |
| .NET reference assemblies | SDK targeting packs (`dotnet/packs/Microsoft.NETCore.App.Ref`, ASP.NET Core, Windows Desktop) |
| .NET Framework reference assemblies | Windows "Reference Assemblies", Mono `*-api` folders, or the `Microsoft.NETFramework.ReferenceAssemblies.*` NuGet packages, nearest version first; native DLLs are skipped |
| NuGet packages | `obj/project.assets.json` from the last restore (exact, transitive); otherwise direct `PackageReference`s from the global packages folder |
| Source generators | Generators from targeting packs and packages run; opt-in generators (configuration binding, request delegate) only when enabled |
| Analyzers | SDK NetAnalyzers with the `analysislevel_*` global config for `AnalysisLevel`/`AnalysisMode`; package analyzers; IDE code-style analyzers; `AdditionalFiles` and `build_property.*` values passed as analyzer options |
| .editorconfig | Every `.editorconfig` up the tree is applied (formatting and diagnostic severities) |
| Compiler settings | `LangVersion` (or the SDK default), `runtime-async` from `Features`, interceptor namespaces, `Nullable`, `AllowUnsafeBlocks`, `OutputType`, `NoWarn` (+ the SDK's default `1701;1702`) |
| Edits on disk | Every query compares file timestamps: changed, added and deleted files are applied; an edited project file triggers a reload |

## Repository layout

```
src/
  RoslynMcp.Analyzers/      netstandard2.0 Roslyn analyzers enforcing this repo's code style (RMCP0001-0005)
  RoslynMcp.Core/           project system, reference resolution, workspace, query and editing services (no MCP dependency)
    IO/                     IFileSystem abstraction (physical + in-memory in tests)
    ProjectSystem/          .sln/.slnx readers, MSBuild-lite evaluator, globbing, project graph, DLL-to-project mapping, search-roots index
    References/             framework/package/HintPath/analyzer resolution (strategy chain)
    Workspace/              AdhocWorkspace builder, implicit usings, compilation options, incremental refresh
    Services/               search, resolve, navigation, references, outline, diagnostics, stack traces, audits
    Editing/                rename, code actions (Roslyn Features), formatting, safe change applier
  RoslynMcp.Server/         MCP host (stdio), composition root, thin tool adapters
tests/
  RoslynMcp.Analyzers.Tests/    analyzer tests (in-memory compilations)
  RoslynMcp.Core.Tests/         in-memory unit tests (fake file system; no disk, MSBuild or network)
  RoslynMcp.IntegrationTests/   sample solutions on disk + end-to-end stdio tests of the server process
  TestAssets/                   MixedSolution (SDK/legacy/HintPath/multi-target), MultiRepo (several solutions)
```

Design notes:

- **Single responsibility / interface segregation:** each concern (solution reading, project evaluation, source
  globbing, framework references, packages, workspace building, each query family, each edit kind) is its own small
  interface.
- **Open/closed:** framework reference lookup is a chain of `IFrameworkReferenceProvider` strategies.
- **Dependency inversion:** services depend on `ISolutionProvider`, `IFileSystem` etc.; only
  `ServiceCollectionExtensions.AddRoslynMcpCore` knows concrete types. MCP tool classes only translate arguments.

## Building and testing

```bash
dotnet build RoslynMcp.slnx
dotnet test RoslynMcp.slnx
```

Package versions are managed centrally in `Directory.Packages.props` (CPM). Core, Server and the tests target
`net11.0` with `runtime-async=on` in `Directory.Build.props`. The compiler-hosted analyzer stays on
`netstandard2.0`. The integration tests check `MethodImplAttributes.Async` on compiled Core and Server methods.

## Code style

The build treats warnings as errors and enforces `.editorconfig` rules via `EnforceCodeStyleInBuild`,
`latest-recommended` CA rules, and this repo's analyzers:

| Rule | Severity | Description |
|---|---|---|
| RMCP0001 | warning | Methods returning `Task`/`ValueTask` end with `Async` (tests, overrides, entry points exempt) |
| RMCP0002 | warning | Private fields use `_camelCase` (constants and `static readonly` exempt) |
| RMCP0003 | error | No `Console.Write*`/`Console.Out`: stdout is the MCP transport |
| RMCP0004 | warning | No `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` on tasks |
| RMCP0005 | warning | No `async void` except event handlers |

## Limitations

- Static MSBuild property functions (`$([MSBuild]::...)`) and targets from SDKs/NuGet packages are not evaluated; string instance
  functions such as `$(Name.EndsWith('Tests'))` are.
- No package restore is performed.
- Analyzers run only on request (`includeAnalyzers`): the SDK's CA analyzers with the project's `AnalysisLevel`/`AnalysisMode`
  rule set, analyzers from NuGet packages, and IDE code-style rules (`includeCodeStyle` or `EnforceCodeStyleInBuild`).
  Targets that packages add to the build are not run, so a package relying on its own targets may behave differently.
- Refactorings that need an options dialog are not offered by `get_code_actions`; change signature and extract interface
  have dedicated tools instead.
- Edits to `.editorconfig` files are picked up on the next reload.
- C# only.
