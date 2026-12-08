using System.Text;

namespace RoslynMcp.Core.ProjectSystem.Evaluation;

/// <summary>
/// Expands <c>$(Property)</c> references and common string instance functions on them, such as
/// <c>$(MSBuildProjectName.EndsWith('Tests'))</c> or <c>$(Name.Replace('.', '_').ToLower())</c>. Static property functions such as <c>$([MSBuild]::...)</c> are not
/// evaluated (that would require MSBuild) and expand to an empty string.
/// </summary>
public static class PropertyExpander
{
    public static string Expand(string? text, IReadOnlyDictionary<string, string> properties)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("$(", StringComparison.Ordinal))
        {
            return text ?? string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var start = text.IndexOf("$(", index, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(text, index, text.Length - index);
                break;
            }

            builder.Append(text, index, start - index);
            var end = FindClosingParenthesis(text, start + 2);
            if (end < 0)
            {
                builder.Append(text, start, text.Length - start);
                break;
            }

            var name = text[(start + 2)..end].Trim();
            if (IsPlainPropertyName(name) && properties.TryGetValue(name, out var value))
            {
                builder.Append(value);
            }
            else if (StringFunctions.TryEvaluate(name, properties) is { } result)
            {
                builder.Append(result);
            }

            index = end + 1;
        }

        return builder.ToString();
    }

    private static int FindClosingParenthesis(string text, int from)
    {
        var depth = 1;
        for (var i = from; i < text.Length; i++)
        {
            if (text[i] == '(')
            {
                depth++;
            }
            else if (text[i] == ')' && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsPlainPropertyName(string name) =>
        name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.');
}
