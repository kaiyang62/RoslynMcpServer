using System.Globalization;
using System.Text;

namespace RoslynMcp.Core.ProjectSystem.Evaluation;

/// <summary>
/// Evaluates MSBuild string instance property functions: <c>Name.EndsWith('x')</c>, <c>Name.Replace('a', 'b').ToLower()</c>,
/// <c>Name.Length</c>. Returns null for anything else, which then expands to an empty string.
/// </summary>
internal static class StringFunctions
{
    public static string? TryEvaluate(string expression, IReadOnlyDictionary<string, string> properties)
    {
        var dot = expression.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0)
        {
            return null;
        }

        var name = expression[..dot].Trim();
        if (!name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
        {
            return null;
        }

        object current = properties.TryGetValue(name, out var value) ? value : string.Empty;
        var position = dot;
        while (position < expression.Length)
        {
            if (expression[position] != '.')
            {
                return null;
            }

            var nameStart = ++position;
            while (position < expression.Length && char.IsLetter(expression[position]))
            {
                position++;
            }

            var member = expression[nameStart..position];
            IReadOnlyList<string> arguments = [];
            if (position < expression.Length && expression[position] == '(')
            {
                if (ParseArguments(expression, ref position) is not { } parsed)
                {
                    return null;
                }

                arguments = parsed;
            }

            if (current is not string text || Invoke(text, member, arguments) is not { } next)
            {
                return null;
            }

            current = next;
        }

        return current switch
        {
            bool flag => flag ? "True" : "False",
            int number => number.ToString(CultureInfo.InvariantCulture),
            string text => text,
            _ => null,
        };
    }

    private static object? Invoke(string text, string member, IReadOnlyList<string> args) => (member, args.Count) switch
    {
        ("Length", 0) => text.Length,
        ("EndsWith", 1) => text.EndsWith(args[0], StringComparison.Ordinal),
        ("StartsWith", 1) => text.StartsWith(args[0], StringComparison.Ordinal),
        ("Contains", 1) => text.Contains(args[0], StringComparison.Ordinal),
        ("Equals", 1) => string.Equals(text, args[0], StringComparison.Ordinal),
        ("IndexOf", 1) => text.IndexOf(args[0], StringComparison.Ordinal),
        ("LastIndexOf", 1) => text.LastIndexOf(args[0], StringComparison.Ordinal),
        ("Replace", 2) => text.Replace(args[0], args[1], StringComparison.Ordinal),
        ("ToLower" or "ToLowerInvariant", 0) => text.ToLowerInvariant(),
        ("ToUpper" or "ToUpperInvariant", 0) => text.ToUpperInvariant(),
        ("Trim", 0) => text.Trim(),
        ("TrimStart", 0) => text.TrimStart(),
        ("TrimEnd", 0) => text.TrimEnd(),
        ("TrimStart", 1) => text.TrimStart(args[0].ToCharArray()),
        ("TrimEnd", 1) => text.TrimEnd(args[0].ToCharArray()),
        ("Substring", 1) when TryIndex(args[0], text.Length, out var from) => text[from..],
        ("Substring", 2) when TryIndex(args[0], text.Length, out var from) && int.TryParse(args[1], CultureInfo.InvariantCulture, out var length)
            && length >= 0 && from + length <= text.Length => text.Substring(from, length),
        _ => null,
    };

    private static bool TryIndex(string value, int length, out int index) =>
        int.TryParse(value, CultureInfo.InvariantCulture, out index) && index >= 0 && index <= length;

    /// <summary>Parses "('a', 2)" starting at the opening parenthesis; quotes may be ' or " or `.</summary>
    private static List<string>? ParseArguments(string expression, ref int position)
    {
        var arguments = new List<string>();
        position++;
        var current = new StringBuilder();
        var sawArgument = false;
        while (position < expression.Length)
        {
            var c = expression[position];
            if (c is '\'' or '"' or '`')
            {
                var close = expression.IndexOf(c, position + 1);
                if (close < 0)
                {
                    return null;
                }

                current.Append(expression, position + 1, close - position - 1);
                sawArgument = true;
                position = close + 1;
            }
            else if (c == ',')
            {
                arguments.Add(current.ToString().Trim());
                current.Clear();
                position++;
            }
            else if (c == ')')
            {
                if (sawArgument || current.ToString().Trim().Length > 0 || arguments.Count > 0)
                {
                    arguments.Add(current.ToString().Trim());
                }

                position++;
                return arguments;
            }
            else if (c == '(')
            {
                return null;
            }
            else
            {
                current.Append(c);
                sawArgument |= !char.IsWhiteSpace(c);
                position++;
            }
        }

        return null;
    }
}
