namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: which [Migration] declarations the generated list takes, in which order, and why the others stay out.
public sealed class MigrationDeclarationTests
{
    private const string Head = "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nnamespace Fixture;\n";

    private const string Up = " { public override void Up(MigrationBuilder b) { } }";

    private static string Contribution(string type, string version, string reversibility, bool down) =>
        "MigrationContribution.For<global::Fixture." + type + ">(\"" + version + "\", Reversibility." + reversibility
        + ", " + (down ? "true" : "false") + ")";

    private static void Lists(IndexOutcome run, params string[] contributions) => Assert.Equal(
        IndexRun.Flat("FixtureSchema.Instance.Contributions(" + string.Join(", ", contributions) + ")"),
        run.Field("FixtureMigrations", "Contributions"));

    private static string Rule(string source, string spanned, string type, string version, string reason) =>
        IndexRun.Error(
            IndexRun.At(source, "[", spanned), "ORMLITE030",
            "[Migration(\"" + version + "\")] on '" + type + "' cannot be emitted because " + reason + ". Declare a "
            + "non-static, non-abstract class that is not generic, is public or internal, derives from "
            + "Neemle.OrmLite.Migration and has a public constructor without parameters. The migration is not emitted.");

    private const string Attribute = "Migration(\"1\", Reversibility.Reversible)";

    private const string Unnameable = "it, or a type it is nested in, is private, protected or private protected, which "
        + "the generated code cannot name";

    private const string Generic = "it is generic, or nested in a generic type, and the generated code cannot supply "
        + "type arguments";

    [Theory]
    [InlineData("public class Outer { [#] private class M : Migration" + Up + " }", "Fixture.Outer.M", Unnameable)]
    [InlineData("public class Outer { [#] protected class M : Migration" + Up + " }", "Fixture.Outer.M", Unnameable)]
    [InlineData("public class Outer { [#] private protected class M : Migration" + Up + " }", "Fixture.Outer.M",
        Unnameable)]
    [InlineData("[#] public class M<T> : Migration" + Up, "Fixture.M<T>", Generic)]
    [InlineData("public class Outer<T> { [#] public class M : Migration" + Up + " }", "Fixture.Outer<T>.M", Generic)]
    [InlineData("[#] file class M : Migration" + Up, "Fixture.M",
        "it is file-local, which the generated file cannot name")]
    [InlineData("[#] public static class M { }", "Fixture.M", "it is a static class")]
    [InlineData("[#] public abstract class M : Migration" + Up, "Fixture.M", "it is abstract")]
    [InlineData("[#] public class M { }", "Fixture.M", "it does not derive from Neemle.OrmLite.Migration")]
    [InlineData("[#] public record M;", "Fixture.M", "it does not derive from Neemle.OrmLite.Migration")]
    [InlineData("[#] public class M : Migration { private M() { } "
        + "public override void Up(MigrationBuilder b) { } }", "Fixture.M",
        "it has no public constructor without parameters")]
    [InlineData("[#] public class M : Migration { public M(int step) { } "
        + "public override void Up(MigrationBuilder b) { } }", "Fixture.M",
        "it has no public constructor without parameters")]
    public void A_class_the_list_cannot_build_is_refused_by_name(string declaration, string type, string reason)
    {
        var source = Head + declaration.Replace("#", Attribute);

        var run = IndexRun.Generate(source);

        run.Reports(Rule(source, Attribute, type, "1", reason));
        Lists(run);
    }

    [Theory]
    [InlineData("public class Outer { [#] internal class M : Migration" + Up + " }", "Outer.M")]
    [InlineData("public class Outer { [#] protected internal class M : Migration" + Up + " }", "Outer.M")]
    [InlineData("public class Outer { [#] public class M : Migration" + Up + " }", "Outer.M")]
    [InlineData("[#] internal class M : Migration" + Up, "M")]
    public void A_class_the_list_can_name_is_emitted(string declaration, string type)
    {
        var run = IndexRun.Generate(Head + declaration.Replace("#", Attribute));

        run.Reports();
        Lists(run, Contribution(type, "1", "Reversible", false));
    }

    [Theory]
    [InlineData("public record struct M;")]
    [InlineData("public struct M { }")]
    public void A_value_type_is_no_migration(string declaration)
    {
        var run = IndexRun.Generate(Head + "[" + Attribute + "] " + declaration, "CS0592");

        run.Reports();
        Lists(run);
    }

    [Fact]
    public void Migrations_are_listed_by_version_and_not_by_declaration()
    {
        var run = IndexRun.Generate(Head
            + "[Migration(\"2\", Reversibility.Reversible)] public class AddedSecond : Migration" + Up + "\n"
            + "[Migration(\"10\", Reversibility.Irreversible)] public class AddedTenth : Migration" + Up + "\n"
            + "[Migration(\"1\", Reversibility.Reversible)] public class AddedFirst : Migration { "
            + "public override void Up(MigrationBuilder b) { } public override void Down(MigrationBuilder b) { } }");

        run.Reports();
        Lists(run,
            Contribution("AddedFirst", "1", "Reversible", true),
            Contribution("AddedTenth", "10", "Irreversible", false),
            Contribution("AddedSecond", "2", "Reversible", false));
    }

    [Fact]
    public void An_empty_version_is_refused_when_it_is_written_as_null()
    {
        const string attribute = "Migration(null!, Reversibility.Reversible)";
        var source = Head + "[" + attribute + "] public class M : Migration" + Up;

        var run = IndexRun.Generate(source);

        run.Reports(Versionless(source, attribute));
        Lists(run);
    }

    private static string Versionless(string source, string attribute) => IndexRun.Error(
        IndexRun.At(source, "[", attribute), "ORMLITE029",
        "[Migration] on 'Fixture.M' has an empty version. The version names the migration in schema_migrations and "
        + "orders it among the others; give it a text such as \"0100_add_notes\". The migration is not emitted.");

    private static string Unnamed(string source, string attribute, string version, string value) => IndexRun.Error(
        IndexRun.At(source, "[", attribute), "ORMLITE006",
        "[Migration(\"" + version + "\")] on 'Fixture.M' declares Reversibility value '" + value + "', which is not a "
        + "named member of Neemle.OrmLite.Reversibility. Declare Reversibility.Reversible or "
        + "Reversibility.Irreversible; default and (Reversibility)0 do not stand for a declaration, so this migration "
        + "is not emitted.");

    [Fact]
    public void A_declaration_without_arguments_has_no_version_and_no_reversibility()
    {
        var source = Head + "[Migration] public class M : Migration" + Up;

        var run = IndexRun.Generate(source, "CS7036");

        run.Reports(Unnamed(source, "Migration", "", "missing"), Versionless(source, "Migration"));
        Lists(run);
    }

    [Theory]
    [InlineData("(Reversibility)7", "7")]
    [InlineData("default", "0")]
    public void A_value_that_names_no_member_is_refused(string argument, string value)
    {
        var attribute = "Migration(\"1\", " + argument + ")";
        var source = Head + "[" + attribute + "] public class M : Migration" + Up;

        var run = IndexRun.Generate(source);

        run.Reports(Unnamed(source, attribute, "1", value));
        Lists(run);
    }

    // The compiler already refuses the argument (CS0182), so the generator's own report of it is allowed and not asked.
    [Fact]
    public void A_mode_that_is_no_constant_leaves_the_migration_out()
    {
        const string attribute = "Migration(\"1\", M.Chosen)";
        var source = Head + "[" + attribute + "] public class M : Migration { "
            + "public static Reversibility Chosen = Reversibility.Reversible; "
            + "public override void Up(MigrationBuilder b) { } }";

        var run = IndexRun.Generate(source, "CS0182");

        Lists(run);
        var others = run.Diagnostics.ToList();
        others.Remove(Unnamed(source, attribute, "1", "null"));
        Assert.Empty(others);
    }

    [Fact]
    public void An_irreversible_migration_with_a_down_is_reported_and_listed_with_it()
    {
        const string attribute = "Migration(\"1\", Reversibility.Irreversible)";
        var source = Head + "public abstract class Step : Migration { public override void Down(MigrationBuilder b) { } }\n"
            + "[" + attribute + "] public class M : Step" + Up;

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "[", attribute), "ORMLITE003",
            "[Migration(\"1\")] on 'Fixture.M' is Reversibility.Irreversible and overrides Down. An irreversible "
            + "migration has no down; remove the Down override or declare Reversibility.Reversible. The entry is "
            + "emitted without a Down."));
        Lists(run, Contribution("M", "1", "Irreversible", true));
    }
}
