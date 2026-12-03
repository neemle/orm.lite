using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-281, the refusals again on the Integration tier (each tier covers the changed lines on its own): what the four builder members
// and the compiler refuse before any statement and without a database, on both providers. The engine behaviour of the same operations
// is in the scenario classes beside this one.
public sealed class CheckConstraintRefusalTests
{
    private static MigrationBuilder Builder(ISqlProvider? provider = null) => new(provider ?? PostgresProvider.Instance);

    private static IEnumerable<ISqlProvider> Providers => [PostgresProvider.Instance, SqliteProvider.Instance];

    private static ColumnPredicate Positive(string column = "a") => ColumnPredicate.Greater(ColumnValue.Column(column), ColumnValue.Integer(0));

    private static Node PositiveNode(string column = "a") => new Compare(CompareOp.Greater, new ColumnRef(column), new IntLit(0));

    [Fact(DisplayName = "the call-time refusals of the four members: a bad name, a bad table, a null predicate, a predicate that reads the clock, a bad column, by parameter name, with nothing added")]
    public void Call_time_refusals()
    {
        var clock = ColumnPredicate.Greater(ColumnValue.Column("a"), ColumnValue.Now());
        foreach (var name in new[] { null, "", "  ", "n\0", "n\ud800" })
        {
            var builder = Builder();
            var table = new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32);
            Assert.Equal("name", Assert.ThrowsAny<ArgumentException>(() => builder.AddCheckConstraint("t", name!, Positive())).ParamName);
            Assert.Equal("name", Assert.ThrowsAny<ArgumentException>(() => builder.DropCheckConstraint("t", name!)).ParamName);
            Assert.Equal("name", Assert.ThrowsAny<ArgumentException>(() => table.Check(name!, Positive())).ParamName);
            Assert.Equal("name", Assert.ThrowsAny<ArgumentException>(() => table.ColumnCheck("a", name!, Positive())).ParamName);
            Assert.Empty(builder.Nodes);
        }
        foreach (var table in new[] { null, "", " ", "t\0" })
        {
            Assert.Equal("table", Assert.ThrowsAny<ArgumentException>(() => Builder().AddCheckConstraint(table!, "ck", Positive())).ParamName);
            Assert.Equal("table", Assert.ThrowsAny<ArgumentException>(() => Builder().DropCheckConstraint(table!, "ck")).ParamName);
        }
        foreach (var column in new[] { null, "", " ", "c\0" })
            Assert.Equal("column", Assert.ThrowsAny<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).ColumnCheck(column!, "ck", Positive())).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => Builder().AddCheckConstraint("t", "ck", null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => new TableBuilder(PostgresProvider.Instance).Check("ck", null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32).ColumnCheck("a", "ck", null!)).ParamName);
        Assert.Throws<ArgumentNullException>(() => TableConstraints.Check(null!, "ck", Positive()));
        Assert.Throws<ArgumentNullException>(() => TableConstraints.ColumnCheck(null!, "a", "ck", Positive()));
        Assert.Contains("ColumnValue.Now", Assert.Throws<ArgumentException>(() => Builder().AddCheckConstraint("t", "ck", clock)).Message, StringComparison.Ordinal);
        Assert.Equal("predicate", Assert.Throws<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).Check("ck", clock)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32).ColumnCheck("a", "ck", clock)).ParamName);
    }

    private static ArgumentException Refused(Action<TableBuilder> build)
    {
        var builder = Builder();
        var refusal = Assert.Throws<ArgumentException>(() => builder.CreateTable("orders", build));
        Assert.Equal("build", refusal.ParamName);
        Assert.Empty(builder.Nodes);
        return refusal;
    }

    [Fact(DisplayName = "the CreateTable-time refusals: a predicate column not declared (either level, exact case), a second column check, a column not declared yet, duplicate names at either level (ASCII-folded; e-acute and E-acute differ)")]
    public void Create_table_refusals()
    {
        Assert.Contains("names column 'ghost'", Refused(t => t.Column("a", ColumnType.Int32).Check("ck", Positive("ghost"))).Message, StringComparison.Ordinal);
        Assert.Contains("names column 'ghost'", Refused(t => t.Column("a", ColumnType.Int32).ColumnCheck("a", "ck", Positive("ghost"))).Message, StringComparison.Ordinal);
        Assert.Contains("names column 'A'", Refused(t => t.Column("a", ColumnType.Int32).Check("ck", Positive("A"))).Message, StringComparison.Ordinal);
        Assert.Contains("no column named 'ghost'", Assert.Throws<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).ColumnCheck("ghost", "ck", Positive())).Message, StringComparison.Ordinal);
        Assert.Contains("already carries the check 'first'", Assert.Throws<ArgumentException>(() =>
            new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32).ColumnCheck("a", "first", Positive()).ColumnCheck("a", "second", Positive())).Message, StringComparison.Ordinal);
        foreach (var refusal in new[]
        {
            Refused(t => t.Column("a", ColumnType.Int32).Check("ck", Positive()).Check("CK", Positive())),
            Refused(t => t.Column("a", ColumnType.Int32).ColumnCheck("a", "ck", Positive()).Check("Ck", Positive())),
            Refused(t => t.Column("a", ColumnType.Int32).Unique("x", "a").Check("X", Positive())),
            Refused(t => t.Column("a", ColumnType.Int32).Check("fk", Positive()).ForeignKey("FK", "a", "p", "id")),
        })
            Assert.Contains("declares the constraint name", refusal.Message, StringComparison.Ordinal);
        Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32).Check("é", Positive()).Check("É", Positive())).Nodes);
    }

    [Fact(DisplayName = "the compiler runs the clock and name rules for a hand-built CheckDef and CreateTable on both providers; identifier limits hold for the constraint and its predicate columns on PostgreSQL only")]
    public void Compiler_rules()
    {
        var column = new ColumnDef("a", new TypeRef(ColumnType.Int32)) { Check = new CheckDef("ck", PositiveNode()) };
        foreach (var provider in Providers)
        {
            Assert.Equal("node", Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(new CreateTable("t", [column], [new CheckDef("CK", PositiveNode())]), provider)).ParamName);
            Assert.Equal("node", Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(new AddConstraint("t", new CheckDef("ck", new Compare(CompareOp.Less, new ColumnRef("a"), new ClockNow()))), provider)).ParamName);
            Assert.Equal("node", Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(new CreateTable("t", [column with { Check = new CheckDef("ck", new Compare(CompareOp.Less, new ColumnRef("a"), new ClockPlusMinutes(new IntLit(5)))) }]), provider)).ParamName);
            DdlCompiler.Validate(new CreateTable("t", [column], [new CheckDef("other", PositiveNode())]), provider);
        }
        foreach (var node in new Node[]
        {
            new AddConstraint("t", new CheckDef(new string('n', 64), PositiveNode())),
            new AddConstraint("t", new CheckDef("ck", PositiveNode(new string('c', 64)))) { IfNotExists = true },
            new CreateTable("t", [column with { Check = new CheckDef(new string('n', 64), PositiveNode()) }]),
            new DropConstraint("t", new string('n', 64), true) { OnlyKind = CatalogConstraintKind.Check },
        })
        {
            Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
            DdlCompiler.Validate(node, SqliteProvider.Instance);
        }
    }

    [Fact(DisplayName = "the add and every drop on a library-owned table, and a guarded add or a check-only drop in a Script, are refused by name on both providers; the guarded add has no static statement")]
    public void Owned_script_and_static_refusals()
    {
        var kind = new DropConstraint("t", "ck") { OnlyKind = CatalogConstraintKind.Check };
        var add = new AddConstraint("t", new CheckDef("ck", PositiveNode()));
        foreach (var provider in Providers)
        {
            Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(add with { Table = MigrationRunner.HistoryTable }, provider));
            Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(kind with { Table = RowHistoryDdl.TableName }, provider));
            Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([add with { IfNotExists = true }]), provider));
            Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([kind]), provider));
            DdlCompiler.Validate(new Script([add]), provider);
        }
        Assert.Throws<NotSupportedException>(() => Builder().AddCheckConstraint("t", "ck", Positive(), ifNotExists: true).Render(PostgresProvider.Instance));
        Assert.Equal(
            "ALTER TABLE \"t\" ADD CONSTRAINT \"ck\" CHECK (\"a\" > 0)",
            Assert.Single(Builder().AddCheckConstraint("t", "ck", Positive()).Render(PostgresProvider.Instance)));
        Assert.Equal(
            "ALTER TABLE \"t\" DROP CONSTRAINT IF EXISTS \"ck\"",
            Assert.Single(Builder().DropCheckConstraint("t", "ck", true).Render(PostgresProvider.Instance)));
        Assert.Throws<NotSupportedException>(() => Builder(SqliteProvider.Instance).AddCheckConstraint("t", "ck", Positive()).Render(SqliteProvider.Instance));
    }

    [Fact(DisplayName = "the plain add is reversible with the kind-checked inverse, the guarded add is unknown with none, a drop is lossy; the CreateTable text carries the clauses on both providers")]
    public void Classification_and_text()
    {
        var plain = new AddConstraint("t", new CheckDef("ck", PositiveNode()));

        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(plain));
        Assert.Equal(new DropConstraint("t", "ck") { OnlyKind = CatalogConstraintKind.Check }, MigrationOps.Inverse(plain));
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(plain with { IfNotExists = true }));
        Assert.Null(MigrationOps.Inverse(plain with { IfNotExists = true }));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(new DropConstraint("t", "ck") { OnlyKind = CatalogConstraintKind.Check }));
        foreach (var provider in Providers)
            Assert.EndsWith(
                ", CONSTRAINT \"ck_t\" CHECK (\"b\" > 0))",
                Assert.Single(Builder(provider).CreateTable("t", t => t
                    .Column("a", ColumnType.Int32).Column("b", ColumnType.Int32).Check("ck_t", Positive("b"))).Render(provider)),
                StringComparison.Ordinal);
    }
}
