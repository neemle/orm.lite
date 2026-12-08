using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-379, group 1 (ADR ea3c74e4 v2 D6-D10): the three foreign key members are three NAMES, and the two Generator
// tables that key on a member's simple name (BuilderCapabilities for ORMLITE016, MigrationScan for ORMLITE017) fail
// open: a name missing from them is silent. Each row below states what each name must do, from the rules of the
// capability and the reversibility, never from reading the tables. The five-string AddForeignKey is the control: its
// rows hold on main and after the rename.
public sealed class ForeignKeyFamilyMatrixTests
{
    private const string Five = "\"fk\", \"t\", \"a\", \"p\", \"id\"";
    private const string Lists = "\"fk\", \"t\", [\"a\"], \"p\", [\"id\"]";
    private const string Actions = "ReferentialAction?, ReferentialAction?, bool";
    private const string OneColumn = "Func<string, string, string, string, string, " + Actions + ", MigrationBuilder>";
    private const string ManyColumns =
        "Func<string, string, System.Collections.Generic.IReadOnlyList<string>, string, "
        + "System.Collections.Generic.IReadOnlyList<string>, " + Actions + ", MigrationBuilder>";

    public static TheoryData<string, string> CapabilityForms() => new()
    {
        { "b.AddForeignKey(" + Five + ");", "AddForeignKey" },
        { "b.AddForeignKeyWithActions(" + Five + ", ReferentialAction.Cascade);", "AddForeignKeyWithActions" },
        { "b.AddCompositeForeignKey(" + Lists + ");", "AddCompositeForeignKey" },
        {
            "b.AddForeignKey(name: \"fk\", table: \"t\", column: \"a\", refTable: \"p\", refColumn: \"id\");",
            "AddForeignKey"
        },
        {
            "b.AddForeignKeyWithActions(name: \"fk\", table: \"t\", column: \"a\", refTable: \"p\", refColumn: \"id\","
            + " onDelete: null);",
            "AddForeignKeyWithActions"
        },
        {
            "b.AddCompositeForeignKey(name: \"fk\", table: \"t\", columns: [\"a\"], refTable: \"p\","
            + " refColumns: [\"id\"]);",
            "AddCompositeForeignKey"
        },
        { "Func<string, string, string, string, string, MigrationBuilder> f = b.AddForeignKey;", "AddForeignKey" },
        { OneColumn + " f = b.AddForeignKeyWithActions;", "AddForeignKeyWithActions" },
        { ManyColumns + " f = b.AddCompositeForeignKey;", "AddCompositeForeignKey" },
    };

    [Theory(DisplayName = "each name, as a call, with named arguments and as a method group, is one ORMLITE016" +
        " naming that member and AlterConstraint")]
    [MemberData(nameof(CapabilityForms))]
    public async Task Each_form_needs_alter_constraint(string statement, string member)
    {
        var found = Assert.Single(await FamilyDiagnostics.CapabilityFindings(statement, "AlterConstraint"));

        Assert.Contains("'MigrationBuilder." + member + "'", found, StringComparison.Ordinal);
        Assert.Contains("AlterConstraint", found, StringComparison.Ordinal);
        Assert.Empty(await FamilyDiagnostics.CapabilityFindings(statement, "CatalogGuard"));
    }

    [Theory(DisplayName = "a constant true ifNotExists on either new name, named or as the eighth positional argument "
        + "(one rule: the analyzer reads the parameter), needs CatalogGuard too; false and absent do not")]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", ifNotExists: true);", "AddForeignKeyWithActions", 1)]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", null, null, true);", "AddForeignKeyWithActions", 1)]
    [InlineData("b.AddCompositeForeignKey(" + Lists + ", ifNotExists: true);", "AddCompositeForeignKey", 1)]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", ifNotExists: false);", "AddForeignKeyWithActions", 0)]
    [InlineData("b.AddCompositeForeignKey(" + Lists + ");", "AddCompositeForeignKey", 0)]
    [InlineData("b.AddForeignKey(" + Five + ");", "AddForeignKey", 0)]
    public async Task A_constant_true_guard_needs_catalog_guard(string statement, string member, int expected)
    {
        var found = await FamilyDiagnostics.CapabilityFindings(statement, "CatalogGuard");

        Assert.Equal(expected, found.Count);
        Assert.All(found, m => Assert.Contains("'MigrationBuilder." + member + "'", m, StringComparison.Ordinal));
        // The capability the diagnostic NAMES, not only that one is emitted: a misspelt name in the table still refuses
        // under a manifest that holds nothing of that name, so the count alone cannot tell it.
        Assert.All(found, m => Assert.Contains("needs the CatalogGuard capability;", m, StringComparison.Ordinal));
        Assert.Single(await FamilyDiagnostics.CapabilityFindings(statement, "AlterConstraint"));
    }

    [Theory(DisplayName = "an unguarded add of any of the three names is invertible: Irreversible although every" +
        " operation has an inverse")]
    [InlineData("b.AddForeignKey(" + Five + ");")]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", ReferentialAction.Cascade);")]
    [InlineData("b.AddCompositeForeignKey(" + Lists + ");")]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", ifNotExists: false);")]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", null, null, false);")]
    public void An_unguarded_add_has_an_inverse(string statement)
    {
        var found = Assert.Single(FamilyDiagnostics.ReversibilityFindings("Irreversible", statement));

        Assert.Contains("Irreversible although every operation of its Up has an automatic inverse", found,
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a guarded add (named, a non-literal, the eighth positional) is Unknown and reported by" +
        " its own name")]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", ifNotExists: true);", "AddForeignKeyWithActions")]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", null, null, true);", "AddForeignKeyWithActions")]
    [InlineData("bool g = Environment.TickCount > 0; b.AddForeignKeyWithActions(" + Five + ", ifNotExists: g);",
        "AddForeignKeyWithActions")]
    [InlineData("b.AddCompositeForeignKey(" + Lists + ", ifNotExists: true);", "AddCompositeForeignKey")]
    [InlineData("b.AddCompositeForeignKey(" + Lists + ", null, null, true);", "AddCompositeForeignKey")]
    [InlineData("bool g = Environment.TickCount > 0; b.AddCompositeForeignKey(" + Lists + ", ifNotExists: g);",
        "AddCompositeForeignKey")]
    public void A_guarded_add_has_no_inverse(string statement, string member)
    {
        var found = Assert.Single(FamilyDiagnostics.ReversibilityFindings("Reversible", statement));

        Assert.Contains("no automatic inverse: " + member + ". Override Down", found, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a literal false at the eighth position, and the five-string member, are not guarded")]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", null, null, false);")]
    [InlineData("b.AddCompositeForeignKey(" + Lists + ", null, null, false);")]
    [InlineData("b.AddForeignKey(" + Five + ");")]
    public void An_unguarded_add_needs_no_down(string statement) =>
        Assert.Empty(FamilyDiagnostics.ReversibilityFindings("Reversible", statement));

    [Fact(DisplayName = "the foreign key family of the builder is exactly the three names of the matrix")]
    public void The_family_census()
    {
        var names = typeof(MigrationBuilder).GetMethods()
            .Select(m => m.Name)
            .Where(n => n.StartsWith("Add", StringComparison.Ordinal)
                && n.Contains("ForeignKey", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["AddCompositeForeignKey", "AddForeignKey", "AddForeignKeyWithActions"], names);
    }

    [Fact(DisplayName = "the refusal of each member names the member the caller wrote, for an undefined action and" +
        " for a list")]
    public void Refusals_name_the_entry_member()
    {
        var builder = new MigrationBuilder(Neemle.OrmLite.Postgres.PostgresProvider.Instance);

        var single = Assert.Throws<ArgumentOutOfRangeException>(
            () => builder.AddForeignKeyWithActions("fk", "t", "a", "p", "id", (ReferentialAction)99));
        var composite = Assert.Throws<ArgumentOutOfRangeException>(
            () => builder.AddCompositeForeignKey("fk", "t", ["a"], "p", ["id"], (ReferentialAction)99));
        var empty = Assert.Throws<ArgumentException>(() => builder.AddCompositeForeignKey("fk", "t", [], "p", []));
        var hole = Assert.Throws<ArgumentNullException>(
            () => builder.AddCompositeForeignKey("fk", "t", [null!], "p", ["id"]));

        Assert.Contains("AddForeignKeyWithActions 'fk': 99 is not", single.Message, StringComparison.Ordinal);
        Assert.Contains("AddCompositeForeignKey 'fk': 99 is not", composite.Message, StringComparison.Ordinal);
        Assert.Contains("AddCompositeForeignKey 'fk' needs at least one column", empty.Message,
            StringComparison.Ordinal);
        Assert.Contains("AddCompositeForeignKey 'fk': element 1 of the list is null", hole.Message,
            StringComparison.Ordinal);
        Assert.Empty(builder.Nodes);
    }

    [Theory(DisplayName = "an ifNotExists that is not a constant warns ORMLITE063 for the CatalogGuard capability "
        + "on either new name, named or as the eighth positional argument; "
        + "a constant, an omitted one and the five-string member do not")]
    [InlineData("bool g = Environment.TickCount > 0; b.AddForeignKeyWithActions(" + Five + ", ifNotExists: g);",
        "AddForeignKeyWithActions", 1)]
    [InlineData("bool g = Environment.TickCount > 0; b.AddForeignKeyWithActions(" + Five + ", null, null, g);",
        "AddForeignKeyWithActions", 1)]
    [InlineData("bool g = Environment.TickCount > 0; b.AddCompositeForeignKey(" + Lists + ", ifNotExists: g);",
        "AddCompositeForeignKey", 1)]
    [InlineData("b.AddForeignKeyWithActions(" + Five + ", ifNotExists: true);", "AddForeignKeyWithActions", 0)]
    [InlineData("b.AddCompositeForeignKey(" + Lists + ");", "AddCompositeForeignKey", 0)]
    [InlineData("b.AddForeignKey(" + Five + ");", "AddForeignKey", 0)]
    public async Task A_non_constant_guard_warns(string statement, string member, int expected)
    {
        var warnings = await FamilyDiagnostics.CapabilityFindings(statement, "CatalogGuard", "ORMLITE063");

        Assert.Equal(expected, warnings.Count);
        // The warning names the member, the argument and the CAPABILITY it is about: a misspelt capability in the
        // table still warns under a manifest that holds nothing of that name, so the count alone cannot tell it.
        Assert.All(warnings, w =>
        {
            Assert.Contains("'MigrationBuilder." + member + "'", w, StringComparison.Ordinal);
            Assert.Contains("an ifNotExists that is not a constant", w, StringComparison.Ordinal);
            Assert.Contains("so it may need the CatalogGuard capability;", w, StringComparison.Ordinal);
        });
    }
}
