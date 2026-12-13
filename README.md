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

Choose one setup below. Each client starts RoslynMcp over stdio. Replace the DLL path with the absolute
path to the [Release build](#build) and the solution path with the `.sln`, `.slnx` or `.csproj` you want to
analyse. On Windows, forward slashes work in JSON and TOML, for example `C:/src/App/App.slnx`.
For read-only access, append `--readOnly true` to the server command or `"--readOnly", "true"` to `args`.

### Codex

Register the server with the [Codex CLI](https://developers.openai.com/codex/mcp/) and check the configuration.

```bash
codex mcp add roslyn -- dotnet "/abs/path/RoslynMcp.Server.dll" --solution "/abs/path/YourSolution.sln"
codex mcp list
```

Alternatively, add this table to `~/.codex/config.toml` for your user or `.codex/config.toml` for a trusted
project. In an interactive Codex session, use `/mcp` to check that `roslyn` is active.

```toml
[mcp_servers.roslyn]
command = "dotnet"
args = ["/abs/path/RoslynMcp.Server.dll", "--solution", "/abs/path/YourSolution.sln"]
```

### GitHub Copilot CLI

The [Copilot CLI](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers)
stores this registration in `~/.copilot/mcp-config.json`.

```bash
copilot mcp add roslyn -- dotnet "/abs/path/RoslynMcp.Server.dll" --solution "/abs/path/YourSolution.sln"
copilot mcp list
```

In an interactive session, run `/mcp get roslyn` to inspect the connection and available tools.
For a repository-specific setup shared with VS Code, use the workspace file below instead.

### GitHub Copilot in VS Code

If you already registered `roslyn` with Copilot CLI on the same host, check **Chat: Open Customizations**
→ **MCP Servers** before adding another entry. For a workspace-specific setup, create or merge the following
into `.mcp.json` at the workspace root. This [Copilot configuration](https://code.visualstudio.com/docs/agents/reference/mcp-configuration)
also works with Copilot CLI.

```json
{
  "mcpServers": {
    "roslyn": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["/abs/path/RoslynMcp.Server.dll", "--solution", "/abs/path/YourSolution.sln"],
      "tools": ["*"]
    }
  }
}
```

If you manage MCP servers through VS Code's `.vscode/mcp.json`, use this alternative. It resolves the
solution relative to the open workspace.

```json
{
  "servers": {
    "roslyn": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["/abs/path/RoslynMcp.Server.dll", "--solution", "${workspaceFolder}/YourSolution.sln"]
    }
  }
}
```

Open Copilot Chat, select **Agent**, and try the [connection check](#check-the-connection).
Review any server trust prompts before starting the server.

### Claude Code

```bash
claude mcp add roslyn -- dotnet /abs/path/RoslynMcp.Server.dll --solution /abs/path/YourSolution.sln
```

### Other clients using `mcpServers`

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

### Check the connection

Ask your agent to run a read-only query.

> Use the roslyn MCP server's get_workspace_info tool. List the loaded projects, target frameworks and any load warnings.

Inspect the tool result to confirm it loaded the intended solution. Then try a symbol from your code.

> Use analyze_impact on OrderService.CreateOrderAsync, then use find_tests to suggest tests to run.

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

### Planning a change

These queries work in read-only mode.

| Tool | Use it to |
|---|---|
| `get_semantic_context` | Pass `filePath` with a 1-based `line` and `column`. Returns visible symbols, enclosing member, constraints, expression type, converted type and nullable flow per target framework. Set `includeExtensions` for extension methods on the expression. |
| `get_project_dependencies` | Show direct dependencies and dependents for all projects or one `projectName`. Set `transitive` to follow all edges. The workspace-wide `cycles` list records project paths before the loader drops back edges. |
| `analyze_impact` | Inspect affected projects and files, implementations, contracts, test counts and shortest inbound reference paths. Set `changeKind` to e.g. `delete`, `signature` or `returnType` for a risk estimate. |
| `find_tests` | Find xUnit, NUnit and MSTest methods with one reference path and a suggested `dotnet test --filter` expression each. Use `includeIndirect: false` to exclude helpers. |
| `validate_changes` | Compare compiler warnings and errors before and after replacing several loaded files in memory. Set `includeAnalyzers` to run project analyzers too. |

`analyze_impact` and `find_tests` follow static references up to `depth` (default 3, maximum 10) and
`maxNodes` (default 150, maximum 1000) per target. Counts include non-call uses such as property reads and
method groups. If `nodeLimitReached` is true, increase `maxNodes` for a wider search. Otherwise,
`truncated` means the next page is available via `offset`. The risk
estimate flags cross-project changes, incomplete traversals, deletion of referenced symbols and contract changes
as high risk. Reflection and runtime dispatch can change actual coverage. Confirm with the test runner.

For `validate_changes`, pass complete file contents for each existing file. For example, to check a return type
change together with its consumer, send

```json
{
  "changes": [
    { "filePath": "/repo/Lib/Api.cs", "newText": "public static class Api { public static long Count => 1L; }" },
    { "filePath": "/repo/App/Use.cs", "newText": "class Use { long Read() => Api.Count; }" }
  ],
  "includeAffectedProjects": true
}
```

The default checks all loaded copies of each file and downstream projects. `valid` means zero introduced
errors. Check `introduced` and `resolved` separately for counts and locations. Diagnostic matching uses the
project, file, containing declaration, diagnostic ID, severity, message and occurrence count. Moving code
between declarations can report a resolved diagnostic and a new one.

### Batch queries and response size

Use `batch_query` for 1–50 symbol names, signatures or documentation IDs on a single workspace snapshot.
Results preserve input order, including duplicates. A missing symbol has its own `error` entry.

```json
{
  "symbols": ["OrderService", "IOrderRepository", "OrderController"],
  "detailLevel": "compact",
  "includeDocumentation": false,
  "includeSource": false,
  "limit": 5,
  "offset": 0
}
```

| Option | Applies to | Behaviour |
|---|---|---|
| `detailLevel` | `batch_query`, `get_symbol_info`, `get_type_members`, `search_symbols` | `compact` omits extra metadata and docs, `normal` preserves defaults, `full` adds source |
| `includeDocumentation` | `batch_query`, `get_symbol_info`, `get_type_members` | Override the level's XML summary setting |
| `includeSource` | The four detail-level tools plus `find_references`, `get_diagnostics`, `analyze_impact`, `validate_changes` | Include declaration text for batch and symbol info, or source lines for the others |
| `offset`, `limit` | All queries in the previous row plus `find_tests` and `get_semantic_context` | Skip then take results after filtering. Paging is per input symbol, scope or diagnostic list. Batch and symbol info use the resolver's maximum of 25 matches per name. |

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
