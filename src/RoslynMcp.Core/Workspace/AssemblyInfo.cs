using System.Text;
using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.Workspace;

/// <summary>Recreates the AssemblyInfo.cs attributes the .NET SDK generates (GenerateAssemblyInfo), which analyzers such as CA1016 look for.</summary>
public static class AssemblyInfo
{
    /// <summary>Returns the assembly attributes, or null for legacy projects and when GenerateAssemblyInfo is false.</summary>
    public static string? Generate(ProjectDefinition project)
    {
        if (project.Style != ProjectStyle.Sdk || IsFalse(project.GetProperty("GenerateAssemblyInfo")))
        {
            return null;
        }

        var version = project.GetProperty("Version") ?? project.GetProperty("VersionPrefix") ?? "1.0.0";
        var numericVersion = version.Split('-', '+')[0];
        var attributes = new (string Name, string? Value)[]
        {
            ("Company", project.GetProperty("Company") ?? project.AssemblyName),
            ("Configuration", project.GetProperty("Configuration")),
            ("FileVersion", project.GetProperty("FileVersion") ?? numericVersion),
            ("InformationalVersion", project.GetProperty("InformationalVersion") ?? version),
            ("Product", project.GetProperty("Product") ?? project.AssemblyName),
            ("Title", project.GetProperty("AssemblyTitle") ?? project.AssemblyName),
            ("Version", project.GetProperty("AssemblyVersion") ?? numericVersion),
        };

        var builder = new StringBuilder();
        foreach (var (name, value) in attributes)
        {
            if (value is not null && !IsFalse(project.GetProperty($"GenerateAssembly{name}Attribute")))
            {
                builder.Append("[assembly: global::System.Reflection.Assembly").Append(name).Append("Attribute(\"")
                    .Append(value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\")]\n");
            }
        }

        foreach (var friend in project.InternalsVisibleTo)
        {
            builder.Append("[assembly: global::System.Runtime.CompilerServices.InternalsVisibleToAttribute(\"").Append(friend).Append("\")]\n");
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    private static bool IsFalse(string? value) => string.Equals(value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
}
