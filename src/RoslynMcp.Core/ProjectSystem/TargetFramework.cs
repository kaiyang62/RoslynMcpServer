using System.Globalization;
using System.Text.RegularExpressions;

namespace RoslynMcp.Core.ProjectSystem;

public enum TargetFrameworkFamily
{
    Unknown,
    NetFramework,
    NetCore,
    NetStandard,
}

/// <summary>A parsed target framework moniker such as <c>net8.0</c>, <c>net472</c> or <c>netstandard2.0</c>.</summary>
public sealed partial record TargetFramework(string Moniker, TargetFrameworkFamily Family, Version Version)
{
    public static TargetFramework Parse(string moniker)
    {
        var normalized = moniker.Trim().ToLowerInvariant();
        var match = MonikerRegex().Match(normalized);
        if (!match.Success)
        {
            return new TargetFramework(normalized, TargetFrameworkFamily.Unknown, new Version(0, 0));
        }

        var name = match.Groups["name"].Value;
        var digits = match.Groups["version"].Value;
        return name switch
        {
            "netstandard" => new TargetFramework(normalized, TargetFrameworkFamily.NetStandard, ParseDotted(digits)),
            "netcoreapp" => new TargetFramework(normalized, TargetFrameworkFamily.NetCore, ParseDotted(digits)),
            _ when digits.Contains('.', StringComparison.Ordinal) => new TargetFramework(normalized, TargetFrameworkFamily.NetCore, ParseDotted(digits)),
            _ => new TargetFramework(normalized, TargetFrameworkFamily.NetFramework, ParseCompact(digits)),
        };
    }

    /// <summary>Builds a framework from legacy <c>TargetFrameworkIdentifier</c>/<c>TargetFrameworkVersion</c> properties.</summary>
    public static TargetFramework FromLegacy(string? identifier, string? version)
    {
        var parsed = ParseDotted((version ?? "v4.0").TrimStart('v', 'V'));
        var compact = string.Concat(parsed.Major, parsed.Minor, parsed.Build > 0 ? parsed.Build.ToString(CultureInfo.InvariantCulture) : string.Empty);
        return identifier?.Trim().ToUpperInvariant() switch
        {
            ".NETSTANDARD" => Parse($"netstandard{parsed.Major}.{parsed.Minor}"),
            ".NETCOREAPP" => Parse($"net{parsed.Major}.{parsed.Minor}"),
            _ => new TargetFramework("net" + compact, TargetFrameworkFamily.NetFramework, parsed),
        };
    }

    /// <summary>The symbols the .NET SDK defines implicitly for this framework (NET8_0, NETFRAMEWORK, ...).</summary>
    public IReadOnlyList<string> GetPreprocessorSymbols()
    {
        var symbols = new List<string>();
        switch (Family)
        {
            case TargetFrameworkFamily.NetFramework:
                symbols.Add("NETFRAMEWORK");
                symbols.Add(Moniker.ToUpperInvariant());
                foreach (var known in s_netFrameworkVersions.Where(v => v <= Version))
                {
                    symbols.Add($"NET{Compact(known)}_OR_GREATER");
                }

                break;
            case TargetFrameworkFamily.NetStandard:
                symbols.Add("NETSTANDARD");
                symbols.Add($"NETSTANDARD{Version.Major}_{Version.Minor}");
                foreach (var known in s_netStandardVersions.Where(v => v <= Version))
                {
                    symbols.Add($"NETSTANDARD{known.Major}_{known.Minor}_OR_GREATER");
                }

                break;
            case TargetFrameworkFamily.NetCore:
                symbols.Add("NETCOREAPP");
                if (Version.Major >= 5)
                {
                    symbols.Add("NET");
                    symbols.Add($"NET{Version.Major}_{Version.Minor}");
                    for (var major = 5; major <= Version.Major; major++)
                    {
                        symbols.Add($"NET{major}_0_OR_GREATER");
                    }
                }
                else
                {
                    symbols.Add($"NETCOREAPP{Version.Major}_{Version.Minor}");
                }

                foreach (var known in s_netCoreAppVersions.Where(v => v <= Version))
                {
                    symbols.Add($"NETCOREAPP{known.Major}_{known.Minor}_OR_GREATER");
                }

                break;
            case TargetFrameworkFamily.Unknown:
            default:
                break;
        }

        return symbols;
    }

    public override string ToString() => Moniker;

    private static readonly Version[] s_netFrameworkVersions =
        new[] { "2.0", "3.5", "4.0", "4.5", "4.5.1", "4.5.2", "4.6", "4.6.1", "4.6.2", "4.7", "4.7.1", "4.7.2", "4.8", "4.8.1" }
            .Select(Version.Parse).ToArray();

    private static readonly Version[] s_netStandardVersions =
        new[] { "1.0", "1.1", "1.2", "1.3", "1.4", "1.5", "1.6", "2.0", "2.1" }.Select(Version.Parse).ToArray();

    private static readonly Version[] s_netCoreAppVersions =
        new[] { "1.0", "1.1", "2.0", "2.1", "2.2", "3.0", "3.1" }.Select(Version.Parse).ToArray();

    private static string Compact(Version version) =>
        string.Concat(version.Major, version.Minor, version.Build > 0 ? version.Build.ToString(CultureInfo.InvariantCulture) : string.Empty);

    private static Version ParseDotted(string digits) =>
        Version.TryParse(digits.Contains('.', StringComparison.Ordinal) ? digits : digits + ".0", out var v) ? v : new Version(0, 0);

    private static Version ParseCompact(string digits) => digits.Length switch
    {
        1 => new Version(int.Parse(digits, CultureInfo.InvariantCulture), 0),
        2 => new Version(digits[0] - '0', digits[1] - '0'),
        _ => new Version(digits[0] - '0', digits[1] - '0', int.Parse(digits[2..], CultureInfo.InvariantCulture)),
    };

    [GeneratedRegex(@"^(?<name>netstandard|netcoreapp|net)(?<version>[0-9][0-9.]*)")]
    private static partial Regex MonikerRegex();
}
