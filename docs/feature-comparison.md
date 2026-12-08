# Feature comparison with other Roslyn MCP servers

Compared in December 2026 against the published tool lists of:

- **SharpLensMcp** 1.6.4 (92 tools, MSBuildWorkspace),
- **RoslynCodeLens.Mcp** 2.22.9 (67 tools, MSBuildWorkspace),
- **SharpToolsMCP** (21 enabled tools),
- **RoslynSense** 0.4.3 (29 tools: diagnostics plus build/run/test/profile/database).

Two other candidates, Holwon.RoslynMcp.Server and carquiza/RoslynMCP, could not be retrieved and are not included.

Legend: ✅ implemented · ➖ covered by another tool · ❌ not implemented (with the reason or priority)

## Where RoslynMcp is different

| | RoslynMcp | Others |
|---|---|---|
| Loading | Reads project XML itself; no MSBuild, about 0.5 s for this repo; several solutions at once | MSBuildWorkspace (design-time build; needs a matching MSBuild/VS; .NET Framework is hard off Windows) |
| Legacy (non-SDK) projects | ✅ explicit Compile items, `Debug\|AnyCPU` conditions, `TargetFrameworkVersion` | via MSBuild where it works |
| `HintPath` DLL references between projects | ✅ mapped back to project references (even if never built, or not in the `.sln`) | ❌ treated as opaque DLLs |
| Multi-targeting | ✅ every framework is analysed as its own inner build; consumers bind to the best match; diagnostics name the frameworks | SharpLens: one project with a framework list; others: not described |
| Editing safety | ✅ every edit checks for new compiler errors (refuses unless `force`), supports preview, merges across frameworks | preview in some (SharpLens, CodeLens) |
| Code-style enforcement of the server itself | ✅ custom analyzers RMCP0001-0005 | — |

## Capability matrix

### Workspace

| Capability | RoslynMcp | SharpLens | CodeLens | SharpTools |
|---|---|---|---|---|
| Load .sln / .slnx / .slnf / .csproj | ✅ `load_solution` (+ auto-load) | ✅ | ✅ | ✅ (.sln) |
| Pick up file edits | ✅ automatic on every query; `refresh_workspace` | `sync_documents` | `rebuild_solution` | — |
| Project structure, references, packages | ✅ `get_workspace_info` | ✅ | ✅ | ✅ |
| Several solutions at once, with references across them | ✅ `--solution "a.sln;b.sln"`, `load_solution append=true` | — | ✅ (one active at a time) | — |
| Find the project behind a DLL from a shared drop folder / other repository | ✅ `--searchRoots` | — | — | — |
| Background tasks | ❌ (not needed at current speeds) | — | ✅ | — |

### Navigation and understanding

| Capability | RoslynMcp | SharpLens | CodeLens | SharpTools |
|---|---|---|---|---|
| Symbol search (substring, camel humps; typo suggestions) | ✅ `search_symbols` | ✅ | ✅ | ✅ (regex) |
| Go to definition | ✅ `go_to_definition` | ✅ | ✅ | ✅ |
| Symbol info incl. framework/NuGet symbols | ✅ `get_symbol_info` | ✅ | ✅ | — |
| Source of one member | ✅ `get_symbol_source` | ✅ | ✅ | ✅ |
| Type members (also referenced assemblies, inherited) | ✅ `get_type_members` | ✅ | ✅ | ✅ |
| File outline | ✅ `get_document_outline` | ✅ | ✅ | ✅ |
| Find references | ✅ `find_references` | ✅ (classified) | ✅ (classified) | ✅ |
| Classify references as read/write/invocation | ✅ `find_references` (`kind` per reference, `kindCounts`, `kinds` filter) | ✅ | ✅ | — |
| Implementations / derived types / overrides | ✅ `find_implementations` | ✅ | ✅ | ✅ |
| Type hierarchy | ✅ `get_type_hierarchy` | ✅ | ✅ | — |
| Callers (direct vs via override) | ✅ `find_callers` | ✅ | ✅ | — |
| Multi-hop call graph, outgoing calls | ✅ `get_call_graph` (outgoing through interfaces into implementations; incoming via interface/base members) | ✅ | ✅ | — |
| Overloads of a method | ➖ name resolution returns all overloads | ✅ | ✅ | — |
| Resolve a stack trace | ✅ `resolve_stack_trace` (async, lambdas, foreign paths) | ✅ | ✅ | — |
| Generated code | ✅ `get_generated_code` | ✅ | ✅ | — |
| Attribute usages, extension methods, operators | ❌ low priority (`search_symbols`/`get_type_members` cover most needs) | ✅ | ✅ | — |

### Diagnostics

| Capability | RoslynMcp | SharpLens | CodeLens | SharpTools |
|---|---|---|---|---|
| Compiler errors/warnings per file/project/solution | ✅ `get_diagnostics` | ✅ | ✅ | — |
| Source generators run | ✅ (incl. opt-in generator gating) | ✅ | ✅ | — |
| Analyzer diagnostics (CA/IDE/third-party analyzers) | ✅ `get_diagnostics includeAnalyzers/includeCodeStyle` (SDK CA rules per `AnalysisLevel`, NuGet analyzers, IDE rules, `.editorconfig` severities) | ✅ | ✅ | — |
| Validate a snippet without writing | ❌ (use `preview` on edits) | ✅ | — | — |

### Editing

| Capability | RoslynMcp | SharpLens | CodeLens | SharpTools |
|---|---|---|---|---|
| Rename (overloads, strings, comments, file, legacy .csproj) | ✅ `rename_symbol` | ✅ | ✅ | ✅ |
| Roslyn code fixes for compiler diagnostics | ✅ `get_code_actions` / `apply_code_action` | ✅ | ✅ | — |
| Roslyn refactorings (extract method/variable, inline, implement interface, generate constructor, encapsulate field, move type to file, convert ...) | ✅ same two tools: every refactoring shipped with Roslyn's Features | ✅ (16 dedicated tools) | ✅ | partly |
| Format document (.editorconfig aware) | ✅ `format_document` | ✅ | — | — |
| Organize / remove unused usings (multi-target aware) | ✅ `organize_usings` | ✅ | — | ✅ |
| Change signature, extract interface | ✅ `change_signature` (call sites, named args, overrides, implementations, `<param>` docs), `extract_interface` | ✅ | ✅ | — |
| Fix all occurrences of a diagnostic | ✅ `fix_all` (compiler, CA, IDE and package-fixer IDs; document/project/solution) | ✅ | — | — |
| Add/overwrite/move member as text | ❌ agents' own editing tools already do this | — | — | ✅ |
| Undo via git branches | ❌ out of scope (use git) | — | — | ✅ |

### Code-quality audits

| Capability | RoslynMcp | SharpLens | CodeLens |
|---|---|---|---|
| Unused code | ✅ `find_unused_symbols` | ✅ | ✅ |
| Complexity metrics | ✅ `get_complexity_metrics` | ✅ | ✅ |
| Data-flow / control-flow analysis | ✅ `analyze_flow` | ✅ | ✅ |
| Async misuse | ➖ enforced at build time by RMCP0004/0005 in this repo; no tool | ✅ | ✅ |
| God objects, large classes, naming, architecture rules, circular dependencies, DI registrations, reflection usage, test coverage mapping, API diffs, IL | ❌ low priority / out of scope | ✅ | ✅ |

### Out of scope

Building, running, testing, profiling and database access (RoslynSense) are better served by the `dotnet` CLI that
agents already have.

## Count

- **First release:** 13 tools, all read-only.
- **Second round:** 23 tools (19 read-only, 4 editing).
- **Now:** 28 tools: 21 read-only, plus 7 that edit files (`rename_symbol`, `apply_code_action`, `format_document`,
  `organize_usings`, `fix_all`, `change_signature`, `extract_interface`), which can be hidden with `--readOnly true`.

`get_code_actions` / `apply_code_action` give access to all of Roslyn's built-in refactorings and fixes (about 100
providers), which several servers otherwise expose as separate tools.

## Suggested next steps, by value

All medium- and high-priority gaps are closed. What remains is low priority:

1. **Attribute usages, extension methods, operators** as dedicated searches.
2. **Validate a snippet** without writing (today: `preview=true` on an edit).
3. **Architecture audits** (circular dependencies, layering rules, DI registrations), if there is demand.
