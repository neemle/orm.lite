using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// A plain override (no ORM attribute) of a root [NotAColumn] or calculated property keeps the root's mapping (ORML-257,
// user decision 2026-11-29); an override with ORM attributes of its own over such a member is still ORMLITE055.
public sealed class PlainOverrideInheritanceTests
{
    private const string Family = """
        [SingleTable("f", "kind")]
        public abstract class R
        {
            public Guid Id { get; set; }
            public string Text { get; set; } = "";
            [NotAColumn] public virtual string Note { get; set; } = "";
            [CalculatedLower(nameof(Text))] public virtual string Low { get; set; } = "";
        }
        [Variant("b")] public sealed class B : R { }
        """;

    [Fact(DisplayName = "a plain override of a root calculated field is that calculated field in the variant's descriptor, and no column")]
    public void The_variant_takes_the_root_calculated_field()
    {
        var run = MappingGenerator.Run(Family + """
            [Variant("a")] public sealed class A : R
            {
                public override string Note { get; set; } = "";
                public override string Low { get; set; } = "";
            }
            """);
        var assembly = run.Load();
        var variant = new GeneratedApi(assembly, "A").Descriptor;
        var root = new GeneratedApi(assembly, "R").Descriptor;

        Assert.Equal(new[] { "Id", "Text", "<discriminator>" }, variant.Columns.Select(c => c.Property));
        Assert.Equal(root.Columns.Select(c => c.Column), variant.Columns.Select(c => c.Column));
        var calculated = Assert.Single(variant.Calculated);
        var expected = Assert.Single(root.Calculated);
        Assert.Equal((expected.Property, expected.Alias, expected.SourceColumn),
            (calculated.Property, calculated.Alias, calculated.SourceColumn));
        Assert.Equal("Low", calculated.Property);
    }

    [Theory(DisplayName = "an override with a mapping attribute of its own over a root member that is no column is ORMLITE055")]
    [InlineData("[Column(\"note\")] public override string Note { get; set; } = \"\";", "Note")]
    [InlineData("[Column(\"low\")] public override string Low { get; set; } = \"\";", "Low")]
    public void An_attributed_override_is_still_refused(string member, string name)
    {
        var run = MappingGenerator.Run(Family + "[Variant(\"a\")] public sealed class A : R { " + member + " }");

        var error = Assert.Single(run.Diagnostics, d => d.Id == "ORMLITE055");
        Assert.Contains("'A' is part of a single-table family and maps '" + name + "' otherwise than its root 'R'", error.GetMessage());
    }
}
