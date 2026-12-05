using RoslynMcp.Core.ProjectSystem.Evaluation;

namespace RoslynMcp.Core.Tests.ProjectSystem;

public sealed class ConditionEvaluatorTests
{
    private static readonly Dictionary<string, string> s_properties = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Configuration"] = "Debug",
        ["Platform"] = "AnyCPU",
        ["TargetFrameworkVersion"] = "v4.7.2",
    };

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(" '$(Configuration)|$(Platform)' == 'Debug|AnyCPU' ", true)]
    [InlineData("'$(Configuration)|$(Platform)' == 'Release|AnyCPU'", false)]
    [InlineData("'$(Configuration)' != 'Release'", true)]
    [InlineData("'$(Missing)' == ''", true)]
    [InlineData("'$(Configuration)' == 'debug'", true)]
    [InlineData("'$(Configuration)' == 'Debug' and '$(Platform)' == 'x86'", false)]
    [InlineData("'$(Configuration)' == 'Debug' or '$(Platform)' == 'x86'", true)]
    [InlineData("!('$(Configuration)' == 'Release')", true)]
    [InlineData("Exists('present.txt')", true)]
    [InlineData("!Exists('absent.txt')", true)]
    [InlineData("'$(TargetFrameworkVersion)' >= 'v4.5'", true)]
    [InlineData("'$(TargetFrameworkVersion)' < 'v4.0'", false)]
    [InlineData("true", true)]
    [InlineData("'$(Undefined)'", false)]
    public void Evaluate_ReturnsExpectedResult(string? condition, bool expected)
    {
        var evaluator = new ConditionEvaluator(path => path.EndsWith("present.txt", StringComparison.Ordinal));

        Assert.Equal(expected, evaluator.Evaluate(condition, s_properties));
    }

    [Fact]
    public void Expand_ReplacesKnownPropertiesAndBlanksUnknownOnes()
    {
        var result = PropertyExpander.Expand(@"$(Configuration)\bin\$(Nope)x", s_properties);

        Assert.Equal(@"Debug\bin\x", result);
    }
}
