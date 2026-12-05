using RoslynMcp.Core.ProjectSystem;

namespace RoslynMcp.Core.References;

/// <summary>A simplified NuGet "nearest framework" rule for choosing lib/ref folders.</summary>
public static class FrameworkCompatibility
{
    public static string? SelectBest(TargetFramework target, IEnumerable<string> candidateMonikers)
    {
        var candidates = candidateMonikers
            .Select(m => (Moniker: m, Framework: TargetFramework.Parse(m)))
            .Where(c => c.Framework.Family != TargetFrameworkFamily.Unknown)
            .ToArray();

        var maxStandard = MaxSupportedNetStandard(target);
        return Newest(candidates.Where(c => c.Framework.Family == target.Family && c.Framework.Version <= target.Version))
            ?? Newest(candidates.Where(c => c.Framework.Family == TargetFrameworkFamily.NetStandard && c.Framework.Version <= maxStandard));
    }

    private static string? Newest(IEnumerable<(string Moniker, TargetFramework Framework)> candidates) =>
        candidates.OrderByDescending(c => c.Framework.Version).Select(c => c.Moniker).FirstOrDefault();


    private static Version MaxSupportedNetStandard(TargetFramework target) => target.Family switch
    {
        TargetFrameworkFamily.NetStandard => target.Version,
        TargetFrameworkFamily.NetCore when target.Version >= new Version(3, 0) => new Version(2, 1),
        TargetFrameworkFamily.NetCore when target.Version >= new Version(2, 0) => new Version(2, 0),
        TargetFrameworkFamily.NetCore => new Version(1, 6),
        TargetFrameworkFamily.NetFramework when target.Version >= new Version(4, 6, 1) => new Version(2, 0),
        TargetFrameworkFamily.NetFramework when target.Version >= new Version(4, 6) => new Version(1, 3),
        TargetFrameworkFamily.NetFramework when target.Version >= new Version(4, 5, 1) => new Version(1, 2),
        TargetFrameworkFamily.NetFramework when target.Version >= new Version(4, 5) => new Version(1, 1),
        _ => new Version(0, 0),
    };
}
