using System.Text.RegularExpressions;

namespace Modern.Core;

/// <summary>Uses a source generator, so it only compiles when generators run.</summary>
public static partial class PersonParser
{
    public static Person? Parse(string text)
    {
        var match = PersonPattern().Match(text);
        return match.Success ? new Person(match.Groups["name"].Value, int.Parse(match.Groups["age"].Value)) : null;
    }

    [GeneratedRegex(@"^(?<name>\w+)\s*\((?<age>\d+)\)$")]
    private static partial Regex PersonPattern();
}
