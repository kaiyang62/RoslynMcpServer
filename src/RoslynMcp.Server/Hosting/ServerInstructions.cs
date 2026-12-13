namespace RoslynMcp.Server.Hosting;

internal static class ServerInstructions
{
    public const string Text = """
        Roslyn-based C# code intelligence for .NET and .NET Framework solutions (SDK-style and legacy projects).
        Prefer these tools over grep/find and over running dotnet build or msbuild:
        - Locate code: search_symbols (by name), then get_document_outline or get_symbol_source instead of reading whole files.
        - To inspect several symbols at once, call batch_query with symbols and detailLevel="compact". Use get_semantic_context for variables and types at a position.
        - Before editing, check analyze_impact and get_project_dependencies. Run validate_changes with proposed file contents to check downstream diagnostics without writing. Use find_tests for candidate tests.
        - Understand usage: find_references (classified; filter with kinds such as write or invocation), find_callers, get_call_graph (multi-hop, outgoing or incoming), find_implementations, get_type_hierarchy, get_symbol_info.
        - After editing: get_diagnostics with filePath checks the edited file in memory in seconds; includeAnalyzers=true adds CA/NuGet analyzer warnings.
        - Change code semantically: rename_symbol, get_code_actions + apply_code_action (fixes and refactorings), organize_usings, format_document, fix_all (one diagnostic ID across a document/project/solution), change_signature, extract_interface. These refuse edits that would break compilation unless force=true, and support preview.
        - Investigate: resolve_stack_trace, get_type_members (also for framework/NuGet types), find_unused_symbols, get_complexity_metrics, get_generated_code, analyze_flow (inputs/outputs of a code range before extracting it).
        Symbols can be identified by name ("Type.Member", optionally with parameter types) or by filePath + 1-based line (+ optional column).
        Multi-targeted projects are analysed once per framework; such projects are named like "Lib(net8.0)".
        Several solutions can be loaded at once (projects shared between them are loaded once); projects outside the loaded solutions are pulled in through ProjectReferences and DLL references.
        The solution in the working directory is loaded automatically; use load_solution to pick another. File edits on disk are picked up automatically.
        """;
}
