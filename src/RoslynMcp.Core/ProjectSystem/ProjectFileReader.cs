using System.Xml.Linq;
using RoslynMcp.Core.IO;
using RoslynMcp.Core.ProjectSystem.Evaluation;

namespace RoslynMcp.Core.ProjectSystem;

/// <summary>
/// A lightweight MSBuild evaluator. It reads the project file, the nearest Directory.Build.props/.targets,
/// Directory.Packages.props and any local imports, evaluates properties in order (honouring conditions),
/// then evaluates items with the final property values, like MSBuild's two evaluation passes.
/// SDK and MSBuild-installed imports are not read; their relevant defaults are applied directly.
/// </summary>
public sealed class ProjectFileReader(IFileSystem fileSystem, ProjectEvaluationOptions options) : IProjectFileReader
{
    private const int MaxImportDepth = 16;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _solutionDirectories = new(PathUtilities.Comparer);

    public ProjectDefinition Read(string projectPath) => Read(projectPath, null, null);

    public ProjectDefinition Read(string projectPath, string targetFramework) => Read(projectPath, targetFramework, null);

    public ProjectDefinition Read(string projectPath, string? targetFramework, string? solutionDirectory)
    {
        var globals = new Dictionary<string, string>(options.GlobalProperties, StringComparer.OrdinalIgnoreCase);
        if (targetFramework is not null)
        {
            globals["TargetFramework"] = targetFramework;
        }

        var solutionDir = solutionDirectory ?? FindSolutionDirectory(Path.GetDirectoryName(Path.GetFullPath(projectPath))!);
        if (solutionDir is not null && !globals.ContainsKey("SolutionDir"))
        {
            // VS and msbuild pass these as global properties when building a solution; legacy HintPaths use $(SolutionDir)packages\...
            var withSlash = Path.TrimEndingDirectorySeparator(Path.GetFullPath(solutionDir)) + Path.DirectorySeparatorChar;
            globals["SolutionDir"] = withSlash;
            globals.TryAdd("SolutionName", Path.GetFileName(Path.TrimEndingDirectorySeparator(withSlash)));
        }

        return Read(projectPath, options with { GlobalProperties = globals });
    }

    /// <summary>The nearest folder at or above the project that contains a .sln or .slnx file.</summary>
    private string? FindSolutionDirectory(string startDirectory)
    {
        for (var directory = startDirectory; !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            var found = _solutionDirectories.GetOrAdd(directory, d =>
                fileSystem.EnumerateFiles(d).Any(f => f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)) ? d : null);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private ProjectDefinition Read(string projectPath, ProjectEvaluationOptions options)
    {
        var fullPath = Path.GetFullPath(projectPath);
        var root = LoadXml(fullPath).Root ?? throw new InvalidDataException($"Project file '{fullPath}' is empty.");
        var sdk = GetSdk(root);
        var evaluation = new Evaluation(fileSystem, fullPath, sdk is not null, options);

        evaluation.ImportNearest("Directory.Build.props");
        evaluation.ImportNearest("Directory.Packages.props");
        evaluation.ProcessFile(fullPath, root, depth: 0);
        evaluation.ImportNearest("Directory.Build.targets");

        return evaluation.Complete(sdk);
    }

    private XDocument LoadXml(string path) => XDocument.Parse(fileSystem.ReadAllText(path));

    private static string? GetSdk(XElement root)
    {
        var sdk = (string?)root.Attribute("Sdk")
            ?? root.Elements().FirstOrDefault(e => e.Name.LocalName == "Sdk")?.Attribute("Name")?.Value
            ?? root.Elements().FirstOrDefault(e => e.Name.LocalName == "Import" && e.Attribute("Sdk") is not null)?.Attribute("Sdk")?.Value;
        return sdk?.Split(';')[0].Split('/')[0].Trim();
    }

    /// <summary>State of one project evaluation.</summary>
    private sealed class Evaluation
    {
        private readonly IFileSystem _fileSystem;
        private readonly string _projectPath;
        private readonly string _projectDirectory;
        private readonly bool _isSdk;
        private readonly ProjectEvaluationOptions _options;
        private readonly Dictionary<string, string> _properties = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _globalPropertyNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _importedFiles = new(PathUtilities.Comparer);
        private readonly List<PendingItem> _items = [];
        private readonly ConditionEvaluator _conditions;

        public Evaluation(IFileSystem fileSystem, string projectPath, bool isSdk, ProjectEvaluationOptions options)
        {
            _fileSystem = fileSystem;
            _projectPath = projectPath;
            _projectDirectory = Path.GetDirectoryName(projectPath)!;
            _isSdk = isSdk;
            _options = options;
            _conditions = new ConditionEvaluator(path => fileSystem.FileExists(ToFullPath(path)) || fileSystem.DirectoryExists(ToFullPath(path)));

            _properties["MSBuildProjectFullPath"] = projectPath;
            _properties["MSBuildProjectDirectory"] = _projectDirectory;
            _properties["MSBuildProjectFile"] = Path.GetFileName(projectPath);
            _properties["MSBuildProjectName"] = Path.GetFileNameWithoutExtension(projectPath);
            _properties["MSBuildProjectExtension"] = Path.GetExtension(projectPath);
            if (isSdk)
            {
                _properties["Platform"] = "AnyCPU";
                _properties["BaseOutputPath"] = "bin" + Path.DirectorySeparatorChar;
                _properties["BaseIntermediateOutputPath"] = "obj" + Path.DirectorySeparatorChar;
            }

            SetGlobal("Configuration", options.Configuration);
            foreach (var (name, value) in options.GlobalProperties)
            {
                SetGlobal(name, value);
            }
        }

        public void ImportNearest(string fileName)
        {
            var path = PathUtilities.FindFileUpwards(_fileSystem, _projectDirectory, fileName);
            if (path is not null)
            {
                TryImport(path, depth: 1);
            }
        }

        public void ProcessFile(string filePath, XElement root, int depth)
        {
            _importedFiles.Add(filePath);
            var previous = (Dir: Get("MSBuildThisFileDirectory"), File: Get("MSBuildThisFile"), Full: Get("MSBuildThisFileFullPath"));
            SetThisFile(filePath);
            ProcessChildren(root, depth);
            _properties["MSBuildThisFileDirectory"] = previous.Dir;
            _properties["MSBuildThisFile"] = previous.File;
            _properties["MSBuildThisFileFullPath"] = previous.Full;
        }

        public ProjectDefinition Complete(string? sdk)
        {
            var targetFrameworks = ResolveTargetFrameworks();
            var items = EvaluateItems();
            var frameworkReferences = items.FrameworkReferences;
            if (sdk is not null && sdk.Contains(".Web", StringComparison.OrdinalIgnoreCase))
            {
                frameworkReferences.Add("Microsoft.AspNetCore.App");
            }

            if (IsTrue(Get("UseWPF")) || IsTrue(Get("UseWindowsForms")))
            {
                frameworkReferences.Add("Microsoft.WindowsDesktop.App");
            }

            return new ProjectDefinition
            {
                FilePath = _projectPath,
                Style = _isSdk ? ProjectStyle.Sdk : ProjectStyle.Legacy,
                Sdk = sdk,
                AssemblyName = NonEmpty(Get("AssemblyName")) ?? Path.GetFileNameWithoutExtension(_projectPath),
                TargetFrameworks = targetFrameworks,
                OutputType = NonEmpty(Get("OutputType")) ?? "Library",
                LangVersion = NonEmpty(Get("LangVersion")),
                Nullable = NonEmpty(Get("Nullable")),
                AllowUnsafeBlocks = IsTrue(Get("AllowUnsafeBlocks")),
                DefineConstants = ResolveDefineConstants(targetFrameworks[0]),
                ImplicitUsings = _isSdk && (IsTrue(Get("ImplicitUsings")) || string.Equals(Get("ImplicitUsings"), "enable", StringComparison.OrdinalIgnoreCase)),
                Usings = items.Usings,
                EnableDefaultCompileItems = _isSdk && !IsFalse(Get("EnableDefaultItems")) && !IsFalse(Get("EnableDefaultCompileItems")),
                CompileItems = items.Compile,
                ProjectReferences = items.ProjectReferences,
                AssemblyReferences = items.AssemblyReferences,
                PackageReferences = items.Packages,
                FrameworkReferences = frameworkReferences.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                InternalsVisibleTo = items.InternalsVisibleTo.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                AdditionalFiles = items.AdditionalFiles.Distinct(PathUtilities.Comparer).ToArray(),
                Properties = new Dictionary<string, string>(_properties, StringComparer.OrdinalIgnoreCase),
            };
        }

        private void ProcessChildren(XElement parent, int depth)
        {
            foreach (var element in parent.Elements())
            {
                switch (element.Name.LocalName)
                {
                    case "PropertyGroup" when Condition(element):
                        foreach (var property in element.Elements().Where(Condition))
                        {
                            SetProperty(property.Name.LocalName, PropertyExpander.Expand(property.Value.Trim(), _properties));
                        }

                        break;
                    case "ItemGroup":
                        foreach (var item in element.Elements())
                        {
                            _items.Add(new PendingItem(item, (string?)element.Attribute("Condition"), Get("MSBuildThisFileDirectory")));
                        }

                        break;
                    case "Import" when Condition(element):
                        ProcessImport(element, depth);
                        break;
                    case "ImportGroup" when Condition(element):
                        ProcessChildren(element, depth);
                        break;
                    case "Choose":
                        ProcessChoose(element, depth);
                        break;
                    default:
                        break;
                }
            }
        }

        private void ProcessChoose(XElement choose, int depth)
        {
            var branch = choose.Elements().FirstOrDefault(e => e.Name.LocalName == "When" && Condition(e))
                ?? choose.Elements().FirstOrDefault(e => e.Name.LocalName == "Otherwise");
            if (branch is not null)
            {
                ProcessChildren(branch, depth);
            }
        }

        private void ProcessImport(XElement import, int depth)
        {
            if (import.Attribute("Sdk") is not null)
            {
                return;
            }

            var raw = PropertyExpander.Expand((string?)import.Attribute("Project"), _properties);
            if (raw.Length == 0 || raw.Contains('*', StringComparison.Ordinal))
            {
                return;
            }

            var thisDirectory = Get("MSBuildThisFileDirectory");
            TryImport(PathUtilities.ToFullPath(thisDirectory.Length > 0 ? thisDirectory : _projectDirectory, raw), depth + 1);
        }

        private void TryImport(string path, int depth)
        {
            if (depth > MaxImportDepth || _importedFiles.Contains(path) || !_fileSystem.FileExists(path))
            {
                return;
            }

            try
            {
                var root = XDocument.Parse(_fileSystem.ReadAllText(path)).Root;
                if (root is not null)
                {
                    ProcessFile(path, root, depth);
                }
            }
            catch (System.Xml.XmlException)
            {
                // An unreadable import should not prevent loading the project itself.
            }
        }

        private ItemResults EvaluateItems()
        {
            var results = new ItemResults();
            foreach (var pending in _items)
            {
                var scope = new Dictionary<string, string>(_properties, StringComparer.OrdinalIgnoreCase)
                {
                    ["MSBuildThisFileDirectory"] = pending.ThisFileDirectory,
                };
                if (!_conditions.Evaluate(pending.GroupCondition, scope) || !_conditions.Evaluate((string?)pending.Element.Attribute("Condition"), scope))
                {
                    continue;
                }

                results.Apply(pending.Element, scope, _projectDirectory);
            }

            results.ApplyCentralVersions();
            return results;
        }

        private TargetFramework[] ResolveTargetFrameworks()
        {
            if (!_isSdk)
            {
                // Legacy targets only honour TargetFrameworkVersion; an inherited TargetFramework is ignored.
                return [TargetFramework.FromLegacy(NonEmpty(Get("TargetFrameworkIdentifier")), NonEmpty(Get("TargetFrameworkVersion")))];
            }

            if (_globalPropertyNames.Contains("TargetFramework") && NonEmpty(Get("TargetFramework")) is { } inner)
            {
                return [TargetFramework.Parse(inner)];
            }

            var multiple = NonEmpty(Get("TargetFrameworks"));
            if (multiple is not null)
            {
                var parsed = multiple.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(TargetFramework.Parse).ToArray();
                if (parsed.Length > 0)
                {
                    return parsed;
                }
            }

            var single = NonEmpty(Get("TargetFramework"));
            if (single is not null)
            {
                return [TargetFramework.Parse(single)];
            }

            var legacyVersion = NonEmpty(Get("TargetFrameworkVersion"));
            if (legacyVersion is not null)
            {
                return [TargetFramework.FromLegacy(NonEmpty(Get("TargetFrameworkIdentifier")), legacyVersion)];
            }

            return [TargetFramework.Parse(_options.FallbackTargetFramework)];
        }

        private string[] ResolveDefineConstants(TargetFramework framework)
        {
            var symbols = Get("DefineConstants")
                .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            if (_isSdk)
            {
                symbols.Add("TRACE");
                symbols.Add(string.Equals(Get("Configuration"), "Release", StringComparison.OrdinalIgnoreCase) ? "RELEASE" : "DEBUG");
            }

            symbols.AddRange(framework.GetPreprocessorSymbols());
            return symbols.Distinct(StringComparer.Ordinal).ToArray();
        }

        private bool Condition(XElement element) => _conditions.Evaluate((string?)element.Attribute("Condition"), _properties);

        private string Get(string name) => _properties.TryGetValue(name, out var value) ? value : string.Empty;

        private void SetProperty(string name, string value)
        {
            if (!_globalPropertyNames.Contains(name))
            {
                _properties[name] = value;
            }
        }

        private void SetGlobal(string name, string value)
        {
            _properties[name] = value;
            _globalPropertyNames.Add(name);
        }

        private void SetThisFile(string path)
        {
            _properties["MSBuildThisFileDirectory"] = Path.GetDirectoryName(path)! + Path.DirectorySeparatorChar;
            _properties["MSBuildThisFile"] = Path.GetFileName(path);
            _properties["MSBuildThisFileFullPath"] = path;
        }

        private string ToFullPath(string path) => PathUtilities.ToFullPath(_projectDirectory, path);

        private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static bool IsTrue(string? value) => string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

        private static bool IsFalse(string? value) => string.Equals(value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record PendingItem(XElement Element, string? GroupCondition, string ThisFileDirectory);

    /// <summary>Accumulates evaluated items in document order.</summary>
    private sealed class ItemResults
    {
        private readonly Dictionary<string, string> _centralVersions = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Id, string? Version)> _packages = [];

        public List<CompileItem> Compile { get; } = [];

        public List<string> ProjectReferences { get; } = [];

        public List<AssemblyReference> AssemblyReferences { get; } = [];

        public List<UsingDirective> Usings { get; } = [];

        public List<string> FrameworkReferences { get; } = [];

        public List<string> InternalsVisibleTo { get; } = [];

        public List<string> AdditionalFiles { get; } = [];

        public List<PackageReference> Packages { get; } = [];

        public void Apply(XElement element, IReadOnlyDictionary<string, string> scope, string projectDirectory)
        {
            string? Attr(string name) =>
                (string?)element.Attribute(name) is { } value ? PropertyExpander.Expand(value, scope) : null;

            string? Meta(string name) =>
                Attr(name) ?? (element.Elements().FirstOrDefault(e => e.Name.LocalName == name) is { } child
                    ? PropertyExpander.Expand(child.Value.Trim(), scope)
                    : null);

            var include = Attr("Include");
            var remove = Attr("Remove");
            var update = Attr("Update");

            switch (element.Name.LocalName)
            {
                case "Compile":
                    foreach (var pattern in Split(include))
                    {
                        Compile.Add(new CompileItem(CompileItemKind.Include, PathUtilities.ToForwardSlashes(pattern), Attr("Exclude") is { Length: > 0 } ex ? PathUtilities.ToForwardSlashes(ex) : null));
                    }

                    foreach (var pattern in Split(remove))
                    {
                        Compile.Add(new CompileItem(CompileItemKind.Remove, PathUtilities.ToForwardSlashes(pattern)));
                    }

                    break;
                case "ProjectReference":
                    ProjectReferences.AddRange(Split(include).Select(p => PathUtilities.ToFullPath(projectDirectory, p)));
                    ProjectReferences.RemoveAll(p => Split(remove).Any(r => PathUtilities.Comparer.Equals(p, PathUtilities.ToFullPath(projectDirectory, r))));
                    break;
                case "Reference":
                    foreach (var reference in Split(include))
                    {
                        var hintPath = Meta("HintPath");
                        AssemblyReferences.Add(new AssemblyReference(
                            reference.Split(',')[0].Trim(),
                            string.IsNullOrWhiteSpace(hintPath) ? null : PathUtilities.ToFullPath(projectDirectory, hintPath)));
                    }

                    AssemblyReferences.RemoveAll(r => Split(remove).Contains(r.Name, StringComparer.OrdinalIgnoreCase));
                    break;
                case "PackageReference":
                    foreach (var id in Split(include))
                    {
                        _packages.Add((id, Meta("VersionOverride") ?? Meta("Version")));
                    }

                    foreach (var id in Split(update))
                    {
                        var index = _packages.FindIndex(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                        if (index >= 0 && (Meta("Version") ?? Meta("VersionOverride")) is { } version)
                        {
                            _packages[index] = (id, version);
                        }
                    }

                    _packages.RemoveAll(p => Split(remove).Contains(p.Id, StringComparer.OrdinalIgnoreCase));
                    break;
                case "PackageVersion":
                    foreach (var id in Split(include))
                    {
                        _centralVersions[id] = Meta("Version") ?? string.Empty;
                    }

                    break;
                case "Using":
                    foreach (var ns in Split(include))
                    {
                        Usings.Add(new UsingDirective(ns, Meta("Alias"), string.Equals(Meta("Static"), "true", StringComparison.OrdinalIgnoreCase)));
                    }

                    Usings.RemoveAll(u => Split(remove).Contains(u.Namespace, StringComparer.Ordinal));
                    break;
                case "FrameworkReference":
                    FrameworkReferences.AddRange(Split(include));
                    break;
                case "InternalsVisibleTo":
                    InternalsVisibleTo.AddRange(Split(include));
                    InternalsVisibleTo.RemoveAll(a => Split(remove).Contains(a, StringComparer.OrdinalIgnoreCase));
                    break;
                case "AdditionalFiles":
                    // Wildcards are not expanded; analyzers mostly use explicitly listed files.
                    AdditionalFiles.AddRange(Split(include).Where(f => !f.Contains('*', StringComparison.Ordinal)).Select(f => PathUtilities.ToFullPath(projectDirectory, f)));
                    break;
                default:
                    break;
            }
        }

        public void ApplyCentralVersions() =>
            Packages.AddRange(_packages.Select(p => new PackageReference(
                p.Id,
                p.Version ?? (_centralVersions.TryGetValue(p.Id, out var central) ? central : null))));

        private static string[] Split(string? value) =>
            string.IsNullOrWhiteSpace(value)
                ? []
                : value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
