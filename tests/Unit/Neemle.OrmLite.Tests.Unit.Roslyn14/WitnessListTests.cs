namespace Neemle.OrmLite.Tests.Unit.Roslyn14;

/// <summary> The witness list of this harness (tests/unit-roslyn14-witness.txt) is written by hand and names the classes
/// that the gate requires to have run and passed. The gate reads the list, not the assembly, so a line deleted from it
/// would leave a class unwitnessed and the gate green, and a class added without its line would never be required. This
/// class ties the two: the list names every test class of this assembly, and only those (ORML-356, post-DEV
/// verification). </summary>
public sealed class WitnessListTests
{
    [Fact(DisplayName = "the witness list of the Roslyn 4.14 harness names every test class of the assembly, and only those")]
    public void The_witness_list_names_every_test_class()
    {
        var listed = File.ReadAllLines(Path.Combine(Repository.Root, "tests", "unit-roslyn14-witness.txt"))
            .Where(l => l.Trim().Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('\t')[0])
            .Order(StringComparer.Ordinal)
            .ToArray();

        var classes = typeof(WitnessListTests).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                && t.GetMethods().Any(m => m.GetCustomAttributes(typeof(FactAttribute), inherit: true).Length > 0))
            .Select(t => t.FullName!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(classes, listed);
    }
}
