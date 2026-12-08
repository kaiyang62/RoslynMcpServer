using RoslynMcp.Core.ProjectSystem.Evaluation;

namespace RoslynMcp.Core.Tests.ProjectSystem;

public sealed class PropertyFunctionTests
{
    private static readonly Dictionary<string, string> s_properties = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MSBuildProjectName"] = "Shop.Core.Tests",
        ["Version"] = "1.2.3-beta",
    };

    [Theory]
    [InlineData("$(MSBuildProjectName.EndsWith('Tests'))", "True")]
    [InlineData("$(MSBuildProjectName.StartsWith('Other'))", "False")]
    [InlineData("$(MSBuildProjectName.Replace('.', '_').ToLower())", "shop_core_tests")]
    [InlineData("$(MSBuildProjectName.Length)", "15")]
    [InlineData("$(MSBuildProjectName.Substring(5))", "Core.Tests")]
    [InlineData("$(Version.Contains(\"beta\"))", "True")]
    [InlineData("v$(Version.Substring(0, 5))!", "v1.2.3!")]
    [InlineData("$(Missing.EndsWith('x'))", "False")]
    public void Expand_EvaluatesStringInstanceFunctions(string text, string expected) =>
        Assert.Equal(expected, PropertyExpander.Expand(text, s_properties));

    [Theory]
    [InlineData("$(MSBuildProjectName.EndsWith('Tests'))", true)]
    [InlineData("!$(MSBuildProjectName.EndsWith('Tests'))", false)]
    [InlineData("'$(MSBuildProjectName.Contains(\"Core\"))' == 'true' and '$(Version)' != ''", true)]
    public void Conditions_UsePropertyFunctions(string condition, bool expected) =>
        Assert.Equal(expected, new ConditionEvaluator(_ => false).Evaluate(condition, s_properties));
}
