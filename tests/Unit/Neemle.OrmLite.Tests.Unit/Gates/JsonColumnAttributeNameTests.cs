using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates;

// ORML-397 (5): the name of the attribute that the package registers as a JsonLite root is defined once, as
// JsonCodecBinding.AttributeName in the generator. The sites that cannot share a constant (the package's targets, two
// test projects' properties, the in-process fixture driver, PackCheck's consumer matrix) hold the same text, and this
// test pins each of them to the constant by reading the text. A site that is edited alone fails here, not in a
// consumer's build.
public sealed class JsonColumnAttributeNameTests
{
    private static readonly string[] Sites =
    [
        "src/Core/assets/Neemle.OrmLite.targets",
        "tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj",
        "tests/AotSmoke/AotSmoke.csproj",
        "tests/Integration/Neemle.OrmLite.Tests.Integration/Mapping/MappingGenerator.cs",
        "scripts/PackCheck.cs",
    ];

    private const string Definition = "src/Generator/JsonCodecBinding.cs";

    private static string Read(string relative) => File.ReadAllText(
        Path.Combine(RuntimeSources.LibraryRoot(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string Constant(string definitionText)
    {
        var match = Regex.Match(definitionText, "AttributeName = \"(?<name>[^\"]+)\"");
        Assert.True(match.Success, Definition + " holds no AttributeName constant");
        return match.Groups["name"].Value;
    }

    // Every spelling in the text that starts with Neemle. and carries JsonColumn must be the constant, and the site
    // must spell it at least once. A regular expression in C# source writes its dots as \\. so those are read as dots.
    private static List<string> Issues(string constant, string site, string text)
    {
        var issues = new List<string>();
        var spellings = Regex.Matches(text.Replace("\\\\.", "."), @"Neemle\.[A-Za-z_.]*JsonColumn[A-Za-z_]*")
            .Select(m => m.Value).ToList();
        if (spellings.Count == 0) issues.Add(site + " does not spell " + constant);
        foreach (var other in spellings.Where(s => s != constant).Distinct())
            issues.Add(site + " spells " + other + " where the constant is " + constant);
        return issues;
    }

    [Fact(DisplayName = "ORML-397 every site of the JsonColumn root name equals JsonCodecBinding.AttributeName")]
    public void Every_site_equals_the_constant()
    {
        var constant = Constant(Read(Definition));

        var issues = Sites.SelectMany(site => Issues(constant, site, Read(site))).ToList();

        Assert.True(issues.Count == 0, string.Join("\n", issues));
    }

    // The text with the name replaced everywhere it is spelled, in the plain form and in the escaped form of a regex.
    private static string Edit(string text, string constant, string mutant) =>
        text.Replace(constant, mutant, StringComparison.Ordinal).Replace(
            constant.Replace(".", "\\\\.", StringComparison.Ordinal),
            mutant.Replace(".", "\\\\.", StringComparison.Ordinal), StringComparison.Ordinal);

    [Theory(DisplayName = "ORML-397 a site edited alone is refused")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_mutated_site_is_refused(int index)
    {
        var constant = Constant(Read(Definition));
        var site = Sites[index];
        var text = Read(site);
        Assert.Empty(Issues(constant, site, text));

        var mutants = new[]
        {
            constant + "X", constant.Replace("OrmLite", "Orm", StringComparison.Ordinal),
            constant.Replace("Attribute", "Attribut", StringComparison.Ordinal), "Neemle.OrmLite.JsonColAttribute",
        };
        foreach (var mutant in mutants)
            Assert.NotEmpty(Issues(constant, site, Edit(text, constant, mutant)));
    }
}
