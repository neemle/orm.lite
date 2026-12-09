using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-379 K6 (a pin of NON-change, ADR ea3c74e4 v3 D14): CreateIndex and CreateUniqueIndex already had two members in
// 0.1.0 (the column-name and the IndexTerm form), so the later overloads lose nothing a 0.1.0 consumer had; the two
// 0.1.0 shapes still convert to their explicit delegates and the call shapes still bind to the 0.1.0 members. A red row
// here is the defect class of the item reaching a name that is NOT renamed: report it, do not adjust the row.
public sealed class IndexOverloadBindingPinTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    [Fact(DisplayName = "K6 the two 0.1.0 shapes of CreateIndex and CreateUniqueIndex convert to their explicit" +
        " delegates")]
    public void K6_explicit_delegates_convert()
    {
        var b = Builder();
        Func<string, string, string[], MigrationBuilder> names = b.CreateIndex;
        Func<string, string, IndexTerm[], MigrationBuilder> terms = b.CreateIndex;
        Func<string, string, string[], MigrationBuilder> uniqueNames = b.CreateUniqueIndex;
        Func<string, string, IndexTerm[], MigrationBuilder> uniqueTerms = b.CreateUniqueIndex;

        Assert.All(
            new Delegate[] { names, terms, uniqueNames, uniqueTerms },
            d => Assert.True(
                d.Method.GetParameters()[2].IsDefined(typeof(ParamArrayAttribute), inherit: false),
                d.Method.ToString()));
    }

    [Fact(DisplayName = "K6 the 0.1.0 call shapes bind to the 0.1.0 members: columns by name, and IndexTerm items")]
    public void K6_call_shapes_bind_to_the_published_members()
    {
        var b = Builder();

        b.CreateIndex("ix_a", "t", "a", "b");
        b.CreateUniqueIndex("ux_a", "t", "a", "b");
        b.CreateIndex("ix_t", "t", IndexTerm.Asc("a"), IndexTerm.Asc("b"));
        b.CreateUniqueIndex("ux_t", "t", IndexTerm.Asc("a"), IndexTerm.Asc("b"));

        Assert.All(b.Nodes, n => Assert.Null(Assert.IsType<CreateIndex>(n).Where));
        Assert.Equal(4, b.Nodes.Count);
    }

    [Fact(DisplayName = "K6 the 0.1.0 call shapes bind to the 0.1.0 members, by the compiler's own overload" +
        " resolution")]
    public void K6_the_compiler_binds_the_published_members()
    {
        var bound = FamilyFixture.BoundMembers(
            "b.CreateIndex(\"ix\", \"t\", \"a\", \"b\");\n"
            + "b.CreateUniqueIndex(\"ux\", \"t\", \"a\", \"b\");\n"
            + "b.CreateIndex(\"ix\", \"t\", IndexTerm.Asc(\"a\"), IndexTerm.Asc(\"b\"));\n"
            + "b.CreateUniqueIndex(\"ux\", \"t\", IndexTerm.Asc(\"a\"), IndexTerm.Asc(\"b\"));");

        Assert.Equal(
            [
                "CreateIndex(string, string, params string[])",
                "CreateUniqueIndex(string, string, params string[])",
                "CreateIndex(string, string, params Neemle.OrmLite.IndexTerm[])",
                "CreateUniqueIndex(string, string, params Neemle.OrmLite.IndexTerm[])",
            ],
            bound.Where(m => m.StartsWith("Create", StringComparison.Ordinal)));
    }
}
