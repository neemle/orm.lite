namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: which calls of an Up the Reversibility audit counts, and which Up it reads.
public sealed class MigrationAuditTests
{
    private const string Types = "public static class Shelf { public static Neemle.OrmLite.Nodes.Node Other() => null!; "
        + "public static Factory Maker() => null!; }\n"
        + "public sealed class Factory { public Neemle.OrmLite.Nodes.Node Make() => null!; }\n";

    private const string Create = "b.CreateTable(\"t\", t => t.Column(\"id\", ColumnType.Uuid)); ";

    private static string Source(string reversibility, string members, string baseType = "Migration") =>
        "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nusing System.Collections.Generic;\nnamespace Fixture;\n" + Types
        + "[Migration(\"1\", Reversibility." + reversibility + ")] public class M : " + baseType + " { " + members + " }";

    private static string Up(string body) => "public override void Up(MigrationBuilder b) { " + body + " }";

    private static string Audit(string source, string reversibility, string finding) => IndexRun.Warning(
        IndexRun.At(source, "[", "Migration(\"1\", Reversibility." + reversibility + ")"), "ORMLITE017",
        "[Migration(\"1\")] on 'Fixture.M' " + finding);

    private static string NoInverse(string source, string names) => Audit(source, "Reversible",
        "declares Reversibility.Reversible and does not override Down, but its Up holds operations with no automatic "
        + "inverse: " + names + ". Override Down or declare Reversibility.Irreversible.");

    private static string AllInvertible(string source) => Audit(source, "Irreversible",
        "declares Reversibility.Irreversible although every operation of its Up has an automatic inverse. Declare "
        + "Reversibility.Reversible so that Down is derived.");

    [Theory]
    [InlineData("b.Add(SoftDeleteColumnDdl.Up(\"t\", \"1\"));")]
    [InlineData("b.Add(ForeignKeyActionDdl.Up(\"t\", \"fk\", new[] { \"a\" }, \"r\", new[] { \"id\" }, "
        + "\"CASCADE\", \"NO ACTION\"));")]
    [InlineData("b.Add(LiveOnlyConversionDdl.Up(\"t\", new[] { \"a\" }, \"deleted_at\", \"ux_a\", \"ux_a_live\", "
        + "false, \"v1\"));")]
    public void A_helper_added_to_the_builder_has_an_automatic_inverse(string body)
    {
        var source = Source("Irreversible", Up(body));

        var run = IndexRun.Generate(source);

        run.Reports(AllInvertible(source));
    }

    [Theory]
    [InlineData("b.Add(Shelf.Other());")]
    [InlineData("b.Add(Shelf.Maker().Make());")]
    [InlineData("b.Add(Own());")]
    [InlineData("var node = SoftDeleteColumnDdl.Up(\"t\", \"1\"); b.Add(node);")]
    public void Any_other_added_node_has_no_automatic_inverse(string body)
    {
        var source = Source("Reversible",
            Up(body) + " private static Neemle.OrmLite.Nodes.Node Own() => null!;");

        var run = IndexRun.Generate(source);

        run.Reports(NoInverse(source, "Add"));
    }

    [Theory]
    [InlineData("new List<int>().Add(3);")]
    [InlineData("_log.Add(2);")]
    [InlineData("this._log.Add(2);")]
    [InlineData("((List<int>)_log).Add(1);")]
    [InlineData("Log().Add(1);")]
    public void A_call_that_does_not_start_at_the_builder_is_not_counted(string other)
    {
        var source = Source("Irreversible",
            Up(Create + other) + " private readonly List<int> _log = new(); private List<int> Log() => _log;");

        var run = IndexRun.Generate(source);

        run.Reports(AllInvertible(source));
    }

    [Fact]
    public void A_chain_that_starts_at_the_builder_is_counted_through()
    {
        var source = Source("Reversible", Up("b.LockTimeout(System.TimeSpan.FromSeconds(1)).DropTable(\"t\");"));

        var run = IndexRun.Generate(source);

        run.Reports(NoInverse(source, "DropTable"));
    }

    [Fact]
    public void An_up_that_hands_the_builder_on_is_not_audited()
    {
        var run = IndexRun.Generate(Source("Reversible",
            Up("b.DropTable(\"t\"); Seed(b);") + " private static void Seed(MigrationBuilder b) { }"));

        run.Reports();
    }

    [Theory]
    [InlineData("Migration", "public void Up(int step) { } ")]
    [InlineData("Stepped", "public override void Up(int step) { } ")]
    public void The_audit_reads_the_up_that_takes_the_builder(string baseType, string earlier)
    {
        var source = "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nnamespace Fixture;\n"
            + "public abstract class Stepped : Migration { public virtual void Up(int step) { } }\n"
            + "[Migration(\"1\", Reversibility.Reversible)] public class M : " + baseType + " { " + earlier
            + Up("b.DropTable(\"t\");") + " }";

        var run = IndexRun.Generate(source);

        run.Reports(NoInverse(source, "DropTable"));
    }

    [Fact]
    public void An_up_that_overrides_nothing_is_not_audited()
    {
        var source = "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nnamespace Fixture;\n"
            + "[Migration(\"1\", Reversibility.Reversible)] public class M { "
            + "public void Up(MigrationBuilder b) { b.DropTable(\"t\"); } }";

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "[", "Migration(\"1\", Reversibility.Reversible)"), "ORMLITE030",
            "[Migration(\"1\")] on 'Fixture.M' cannot be emitted because it does not derive from "
            + "Neemle.OrmLite.Migration. Declare a non-static, non-abstract class that is not generic, is public or "
            + "internal, derives from Neemle.OrmLite.Migration and has a public constructor without parameters. The "
            + "migration is not emitted."));
    }

    [Fact]
    public void An_up_that_takes_more_than_the_builder_is_not_audited()
    {
        var run = IndexRun.Generate(
            Source("Reversible", "public override void Up(MigrationBuilder b, __arglist) { b.DropTable(\"t\"); }"),
            "CS0115", "CS0534");

        run.Reports();
    }

    [Fact]
    public void An_inherited_up_of_invertible_operations_agrees_with_a_reversible_declaration()
    {
        var source = "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nnamespace Fixture;\n"
            + "public abstract class Stepped : Migration { " + Up(Create) + " }\n"
            + "[Migration(\"1\", Reversibility.Reversible)] public class M : Stepped { }";

        var run = IndexRun.Generate(source);

        run.Reports();
    }
}
