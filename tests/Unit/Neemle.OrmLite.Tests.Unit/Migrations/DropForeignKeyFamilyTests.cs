namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-379, group 2 (ADR ea3c74e4 v3, D11, D12): DropForeignKey is the two-string member of the published package and
// the ONLY member of its name; the guarded drop of ORML-277 is DropForeignKeyGuarded. The rows below are the property
// that a published name keeps its natural delegate type and its name-only lookup.
public sealed class DropForeignKeyFamilyTests
{
    [Fact(DisplayName = "exactly one public DropForeignKey, of two string parameters named name and table;" +
        " no priority")]
    public void G1_the_published_drop_is_the_only_member_of_its_name()
    {
        var member = Assert.Single(FamilyFixture.Public("DropForeignKey"));

        Assert.Equal([typeof(string), typeof(string)], FamilyFixture.ParameterTypes(member));
        Assert.Equal(["name", "table"], FamilyFixture.ParameterNames(member));
        Assert.Equal(typeof(MigrationBuilder), member.ReturnType);
        Assert.False(FamilyFixture.HasPriority(member));
    }

    [Fact(DisplayName = "exactly one public DropForeignKeyGuarded (string name, string table, bool ifExists)," +
        " no default, no priority")]
    public void G1_the_guarded_drop_has_a_name_of_its_own()
    {
        var member = Assert.Single(FamilyFixture.Public("DropForeignKeyGuarded"));

        Assert.Equal([typeof(string), typeof(string), typeof(bool)], FamilyFixture.ParameterTypes(member));
        Assert.Equal(["name", "table", "ifExists"], FamilyFixture.ParameterNames(member));
        Assert.All(member.GetParameters(), p => Assert.False(p.IsOptional));
        Assert.False(FamilyFixture.HasPriority(member));
    }

    [Fact(DisplayName = "the method group of DropForeignKey infers Func<string, string, MigrationBuilder>;" +
        " the explicit delegate agrees")]
    public void G2_natural_delegate_type()
    {
        var control = FamilyFixture.ErrorsFor(
            "System.Func<string, string, MigrationBuilder> drop = b.DropForeignKey; drop(\"fk\", \"t\");");
        Assert.True(control.Length == 0, FamilyFixture.Joined(control));

        var inferred = FamilyFixture.ErrorsFor("var drop = b.DropForeignKey; drop(\"fk\", \"t\");");

        Assert.True(inferred.Length == 0,
            "A method group of DropForeignKey has no natural type:\n" + FamilyFixture.Joined(inferred));
    }

    [Fact(DisplayName = "a lookup of DropForeignKey by name alone is not ambiguous and finds the two-string member")]
    public void G2_name_only_lookup()
    {
        var method = typeof(MigrationBuilder).GetMethod("DropForeignKey");

        Assert.NotNull(method);
        Assert.Equal([typeof(string), typeof(string)], FamilyFixture.ParameterTypes(method!));
    }

    public static TheoryData<string, string> CapabilityForms() => new()
    {
        { "b.DropForeignKey(\"fk\", \"t\");", "DropForeignKey" },
        { "b.DropForeignKey(name: \"fk\", table: \"t\");", "DropForeignKey" },
        { "Func<string, string, MigrationBuilder> f = b.DropForeignKey;", "DropForeignKey" },
        { "b.DropForeignKeyGuarded(\"fk\", \"t\", true);", "DropForeignKeyGuarded" },
        { "b.DropForeignKeyGuarded(name: \"fk\", table: \"t\", ifExists: false);", "DropForeignKeyGuarded" },
        { "Func<string, string, bool, MigrationBuilder> f = b.DropForeignKeyGuarded;", "DropForeignKeyGuarded" },
    };

    [Theory(DisplayName = "each name, as a call, with named arguments and as a method group, is one ORMLITE016" +
        " naming that member and AlterConstraint")]
    [MemberData(nameof(CapabilityForms))]
    public async Task G3_each_form_needs_alter_constraint(string statement, string member)
    {
        var found = Assert.Single(await FamilyDiagnostics.CapabilityFindings(statement, "AlterConstraint"));

        Assert.Contains("'MigrationBuilder." + member + "'", found, StringComparison.Ordinal);
        Assert.Contains("AlterConstraint", found, StringComparison.Ordinal);
        Assert.Empty(await FamilyDiagnostics.CapabilityFindings(statement, "CatalogGuard"));
    }

    [Theory(DisplayName = "a drop of either name is lossy: a Reversible declaration without Down is reported by" +
        " that name")]
    [InlineData("b.DropForeignKey(\"fk\", \"t\");", "DropForeignKey")]
    [InlineData("b.DropForeignKey(name: \"fk\", table: \"t\");", "DropForeignKey")]
    [InlineData("b.DropForeignKeyGuarded(\"fk\", \"t\", true);", "DropForeignKeyGuarded")]
    [InlineData("b.DropForeignKeyGuarded(\"fk\", \"t\", ifExists: false);", "DropForeignKeyGuarded")]
    public void G3_a_drop_has_no_inverse(string statement, string member)
    {
        var found = Assert.Single(FamilyDiagnostics.ReversibilityFindings("Reversible", statement));

        Assert.Contains("no automatic inverse: " + member + ". Override Down", found, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the drop family of the builder is exactly the two names of the matrix")]
    public void G4_the_family_census()
    {
        var names = typeof(MigrationBuilder).GetMethods()
            .Select(m => m.Name)
            .Where(n => n.StartsWith("Drop", StringComparison.Ordinal)
                && n.Contains("ForeignKey", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["DropForeignKey", "DropForeignKeyGuarded"], names);
    }

    [Fact(DisplayName = "the guarded drop is Lossy and not Unknown: the scan lists Lossy names before Unknown ones," +
        " whatever the order written")]
    public void G3_the_guarded_drop_is_classed_lossy()
    {
        const string guardedAdd = "b.AddForeignKeyWithActions(\"fk\", \"t\", \"a\", \"p\", \"id\", ifNotExists: true);";

        var drop = Assert.Single(FamilyDiagnostics.ReversibilityFindings(
            "Reversible", guardedAdd + " b.DropForeignKeyGuarded(\"fk\", \"t\", true);"));
        var plain = Assert.Single(FamilyDiagnostics.ReversibilityFindings(
            "Reversible", guardedAdd + " b.DropForeignKeyGuarded(\"fk\", \"t\", ifExists: false);"));

        const string expected = "no automatic inverse: DropForeignKeyGuarded, AddForeignKeyWithActions. Override Down";
        Assert.Contains(expected, drop, StringComparison.Ordinal);
        Assert.Contains(expected, plain, StringComparison.Ordinal);
    }
}
