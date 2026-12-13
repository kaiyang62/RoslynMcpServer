# RoslynMcp

An MCP server that gives coding agents Roslyn-powered C# code intelligence: find symbols, references and compiler
errors semantically instead of grepping or building, and rename/refactor safely. It works with .NET and .NET
Framework, SDK-style and legacy projects, several solutions at once, and projects that reference each other through
DLLs (`HintPath`). It never runs MSBuild.

## Requirements

- .NET 11 SDK (11.0.100 or later in the 11.0 line) to build, and .NET 11 runtime to run the server.
  Analysed projects can still target earlier frameworks.
- For .NET Framework projects on macOS/Linux, or without Visual Studio: the
  `Microsoft.NETFramework.ReferenceAssemblies.net4xx` packages in your NuGet cache (any `dotnet restore` of a project
  targeting `net4xx` downloads them) or Mono. Without them the server still works, but with approximate references,
  and says so in `get_workspace_info`.
- Run `dotnet restore` on SDK-style projects once so NuGet packages (including transitive ones) resolve.

## Build

```bash
dotnet build src/RoslynMcp.Server -c Release
```

The server is `src/RoslynMcp.Server/bin/Release/net11.0/RoslynMcp.Server.dll`.
Core and Server use [Runtime Async](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/runtime).
Each loaded project keeps its own compiler settings.

## Register with your agent

Claude Code:

```bash
claude mcp add roslyn -- dotnet /abs/path/RoslynMcp.Server.dll --solution /abs/path/YourSolution.sln
```

Any MCP client (`.mcp.json`, Claude Desktop, ...):

```json
{
  "mcpServers": {
    "roslyn": {
      "command": "dotnet",
      "args": ["/abs/path/RoslynMcp.Server.dll", "--solution", "/abs/path/YourSolution.sln"]
    }
  }
}
```

## Choosing what to load

| Situation | Arguments |
|---|---|
| One solution | `--solution C:\src\RepoA\RepoA.sln` |
| Solution in the agent's working directory | omit `--solution` (a single `.slnx`, `.sln` or `.csproj` there is loaded) |
| **Several solutions whose projects reference each other** | `--solution "C:\src\RepoA\RepoA.sln;C:\src\RepoB\RepoB.sln"` |
| Projects reference DLLs from a shared folder (e.g. `..\..\Binaries\Common.dll`) built by projects in other repositories | add `--searchRoots C:\src` (the folder containing all repositories) |

With several solutions, a project shared by them is loaded once, and references, callers, implementations and renames
cross solutions. Projects that are not in a loaded solution are still pulled in when a loaded project references them:

- through a `ProjectReference`;
- through a `HintPath` DLL in that project's `bin` folder (`..\..\RepoB\Lib\bin\Debug\Lib.dll`);
- through a DLL anywhere else, if `--searchRoots` covers the project that builds it (matched by assembly name; the
  nearest project wins and a warning is reported when several match).

The agent can also change what is loaded at runtime with `load_solution` (`path` can list several files separated by
`;`; `append=true` adds to what is loaded).

`get_workspace_info` shows every loaded project with its solution(s), frameworks and references, and warnings for
anything that could not be resolved, such as a DLL whose project was not found. Check it first when results look
incomplete.

## Options

Pass as `--name value`, or set the environment variable `ROSLYN_MCP_NAME` (e.g. `ROSLYN_MCP_SEARCHROOTS`).

| Option | Default | Meaning |
|---|---|---|
| `solution` | auto-detect | Solutions/projects to load, separated by `;` |
| `searchRoots` | none | Folders, separated by `;`, searched for the projects behind referenced DLLs |
| `configuration` | `Debug` | Configuration for conditions such as `'$(Configuration)' == 'Debug'` |
| `allTargetFrameworks` | `true` | Analyse every framework of multi-targeted projects; `false` analyses only the first |
| `readOnly` | `false` | Hide the tools that modify files |
| `workingDirectory` | current directory | Where relative paths and auto-detection start |
| `logDirectory` | per-user app data (`%LOCALAPPDATA%\RoslynMcp\logs` on Windows) | Where the error log is written |

## Logs

The server writes nothing to the console. Unexpected exceptions, with stack traces, go to
`roslyn-mcp-YYYYMMDD.log` in `logDirectory` (one file per day, 14 kept, shared by all running servers). Expected
problems such as an unknown symbol are returned to the agent as tool errors and not logged. When a tool reports
"Unexpected error … details are in the server log", the log has the full exception.

## Tools

Identify a symbol by name (`OrderService`, `Shop.OrderService.Place`, `Place(int, string)`, or a documentation ID like
`M:Shop.OrderService.Place(System.Int32)`), or by `filePath` + 1-based `line` (+ optional `column`). Misspelled names
get "did you mean" suggestions. Multi-targeted projects appear once per framework, e.g. `Lib(net48)` and
`Lib(net8.0)`; passing `projectName: "Lib"` covers all of them.

### Understanding code

| Tool | Use it to |
|---|---|
| `search_symbols` | Find a type or member by name, including C# 15 unions with `kind: "union"` |
| `get_document_outline` | See types and members with line ranges, including extension blocks and their indexers |
| `get_symbol_source` | Read one method/property/class only |
| `go_to_definition` | Jump from a usage to the declaration |
| `get_symbol_info` | Inspect signatures, modifiers, docs, base types and `unionCaseTypes`, including for framework/NuGet symbols |
| `get_type_members` | List a type's members (also framework/NuGet types, optionally inherited) |
| `find_references` | Find every real usage across all loaded projects, each tagged read/write/invocation/creation/...; filter with `kinds` |
| `find_callers` | Find who calls a method |
| `get_call_graph` | Multi-hop call tree, outgoing (what it calls, through interfaces into implementations) or incoming |
| `find_implementations` | Find implementations, derived classes and overrides |
| `get_type_hierarchy` | See base types, interfaces and derived types. For `closed` types, `closedHierarchy` lists direct descendants and whether the set is complete |
| `resolve_stack_trace` | Map an exception's stack frames to source lines |
| `get_generated_code` | Read source-generator output |
| `find_unused_symbols` | Find dead code |
| `get_complexity_metrics` | Find the most complex methods |
| `analyze_flow` | Data flow (inputs, outputs, captured variables) and control flow (exits, returns) of a statement range or expression |

### Checking code

| Tool | Use it to |
|---|---|
| `get_diagnostics` | Get compiler errors/warnings for a file (fastest; use after each edit), a project, or everything, without building; `includeAnalyzers` adds CA/NuGet analyzer results, `includeCodeStyle` adds IDE rules |

### Changing code

| Tool | Use it to |
|---|---|
| `rename_symbol` | Rename across all loaded solutions, frameworks, overrides and implementations; renames the type's file and legacy `.csproj` entries |
| `get_code_actions` | List the fixes and refactorings available at a position or selection |
| `apply_code_action` | Apply one of them by title (e.g. "Implement interface", "Extract method", "using System.Text;") |
| `organize_usings` | Remove unnecessary usings and sort |
| `format_document` | Format a file following `.editorconfig` |
| `fix_all` | Apply the fix for one diagnostic ID everywhere in a document, project or solution |
| `change_signature` | Reorder, add, remove or rename parameters and update every call site, override and implementation |
| `extract_interface` | Create an interface from a type's public members and implement it |

All of these accept `preview=true` to see the changed lines without writing. An edit that would introduce compiler
errors is not written; the errors are returned instead, and `force=true` applies it anyway. Start the server with
`--readOnly true` to remove them.

### Workspace

| Tool | Use it to |
|---|---|
| `get_workspace_info` | Check load warnings, each project's effective C# `languageVersion` and its `runtimeAsync` flag when explicitly set |
| `load_solution` | Load or add solutions at runtime |
| `refresh_workspace` | See what changed on disk (every query already picks up file changes) |
