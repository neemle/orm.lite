using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-286, the refusals again on the Integration tier (each tier covers the changed lines on its own): what the three builder
// members and the compiler refuse before any statement and without a database, on both providers. The engine behaviour of the same
// operations is in the scenario classes beside this one.
public sealed class UniqueConstraintRefusalTests
{
    private static MigrationBuilder Builder(ISqlProvider? provider = null) => new(provider ?? PostgresProvider.Instance);

    private static NodeList Cols(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    private static IEnumerable<ISqlProvider> Providers => [PostgresProvider.Instance, SqliteProvider.Instance];

    [Fact(DisplayName = "the call-time refusals of the three members: a null, empty, blank, repeated or null-holding column list, a bad name and a bad table, by parameter name, with nothing added")]
    public void Call_time_refusals()
    {
        string?[][] bad = [[], ["a", ""], ["a", " "], ["a", "a"], ["a", "b\0"], ["a", null]];
        foreach (var columns in bad)
        {
            var builder = Builder();
            Assert.Equal("columns", Assert.ThrowsAny<ArgumentException>(() => builder.AddUniqueConstraint("t", "uq", columns!)).ParamName);
            Assert.Equal("columns", Assert.ThrowsAny<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).PrimaryKey(columns!)).ParamName);
            Assert.Equal("columns", Assert.ThrowsAny<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).Unique("uq", columns!)).ParamName);
            Assert.Empty(builder.Nodes);
        }
        Assert.Throws<ArgumentNullException>(() => Builder().AddUniqueConstraint("t", "uq", (IReadOnlyList<string>)null!));
        Assert.Throws<ArgumentNullException>(() => TableConstraints.PrimaryKey(new TableBuilder(PostgresProvider.Instance), null!));
        foreach (var name in new[] { null, "", "  ", "n\0", "n\ud800" })
        {
            Assert.Equal("name", Assert.ThrowsAny<ArgumentException>(() => Builder().AddUniqueConstraint("t", name!, "a")).ParamName);
            Assert.Equal("name", Assert.ThrowsAny<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).Unique(name!, "a")).ParamName);
        }
        foreach (var table in new[] { null, "", " ", "t\0" })
            Assert.Equal("table", Assert.ThrowsAny<ArgumentException>(() => Builder().AddUniqueConstraint(table!, "uq", "a")).ParamName);
        Assert.Throws<ArgumentNullException>(() => TableConstraints.Unique(null!, "uq", "a"));
    }

    private static ArgumentException Refused(Action<TableBuilder> build)
    {
        var builder = Builder();
        var refusal = Assert.Throws<ArgumentException>(() => builder.CreateTable("orders", build));
        Assert.Equal("build", refusal.ParamName);
        Assert.Empty(builder.Nodes);
        return refusal;
    }

    [Fact(DisplayName = "the CreateTable-time refusals, in either call order: undeclared, nullable, beside a column-level key, twice, two column-level keys, duplicate names (ASCII-folded; e-acute and E-acute differ)")]
    public void Create_table_refusals()
    {
        Assert.Contains("names column 'ghost'", Refused(t => t.Column("a", ColumnType.Int32, nullable: false).PrimaryKey("a", "ghost")).Message, StringComparison.Ordinal);
        Assert.Contains("names column 'ghost'", Refused(t => t.PrimaryKey("ghost").Column("a", ColumnType.Int32, nullable: false)).Message, StringComparison.Ordinal);
        Assert.Contains("names column 'ghost'", Refused(t => t.Column("a", ColumnType.Int32).Unique("uq", "a", "ghost")).Message, StringComparison.Ordinal);
        Assert.Contains("declared nullable", Refused(t => t.Column("a", ColumnType.Int32).PrimaryKey("a")).Message, StringComparison.Ordinal);
        Assert.Contains("declared primaryKey: true", Refused(t => t.PrimaryKey("a").Column("a", ColumnType.Int32, nullable: false).Column("id", ColumnType.Int32, nullable: false, primaryKey: true)).Message, StringComparison.Ordinal);
        Assert.Contains("PrimaryKey was called 2 times", Refused(t => t.Column("a", ColumnType.Int32, nullable: false).PrimaryKey("a").PrimaryKey("a")).Message, StringComparison.Ordinal);
        Assert.Contains("both declared primaryKey: true", Refused(t => t.Column("a", ColumnType.Int32, nullable: false, primaryKey: true).Column("b", ColumnType.Int32, nullable: false, primaryKey: true)).Message, StringComparison.Ordinal);
        foreach (var refusal in new[]
        {
            Refused(t => t.Column("a", ColumnType.Int32).Unique("uq", "a").Unique("UQ", "a")),
            Refused(t => t.Column("a", ColumnType.Int32).Unique("fk", "a").ForeignKey("FK", "a", "p", "id")),
        })
            Assert.Contains("declares the constraint name", refusal.Message, StringComparison.Ordinal);
        Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32).Unique("é", "a").Unique("É", "a")).Nodes);
    }

    [Fact(DisplayName = "the compiler runs the name rule for a hand-built CreateTable (definitions in either list) and not the key rules; identifier limits hold for the constraint and its columns on PostgreSQL only")]
    public void Compiler_rules()
    {
        var table = new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)), new UniqueDef("uq", Cols("a"))], [new ForeignKeyDef("UQ", Cols("a"), "p", Cols("id"))]);
        foreach (var provider in Providers)
        {
            Assert.Equal("node", Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(table, provider)).ParamName);
            DdlCompiler.Validate(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)), new TablePrimaryKey(Cols("a", "ghost"))]), provider);
        }
        foreach (var node in new Node[]
        {
            new AddConstraint("t", new UniqueDef(new string('n', 64), Cols("a"))),
            new AddConstraint("t", new UniqueDef("uq", Cols(new string('c', 64)))) { IfNotExists = true },
        })
        {
            Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
            DdlCompiler.Validate(node, SqliteProvider.Instance);
        }
    }

    [Fact(DisplayName = "the add on a library-owned table, and a guarded add or a kind-checked drop in a Script, are refused by name on both providers; the guarded add has no static statement")]
    public void Owned_script_and_static_refusals()
    {
        var kind = new DropConstraint("t", "uq") { OnlyKind = CatalogConstraintKind.Unique };
        foreach (var provider in Providers)
        {
            Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(new AddConstraint(MigrationRunner.HistoryTable, new UniqueDef("uq", Cols("a"))), provider));
            Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([new AddConstraint("t", new UniqueDef("uq", Cols("a"))) { IfNotExists = true }]), provider));
            Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(new Script([kind]), provider));
            DdlCompiler.Validate(new Script([new AddConstraint("t", new UniqueDef("uq", Cols("a")))]), provider);
        }
        Assert.Throws<NotSupportedException>(() => Builder().AddUniqueConstraint("t", "uq", "a", ifNotExists: true).Render(PostgresProvider.Instance));
        Assert.Equal(
            "ALTER TABLE \"t\" ADD CONSTRAINT \"uq\" UNIQUE (\"b\", \"a\")",
            Assert.Single(Builder().AddUniqueConstraint("t", "uq", ["b", "a"]).Render(PostgresProvider.Instance)));
        Assert.Throws<NotSupportedException>(() => Builder(SqliteProvider.Instance).AddUniqueConstraint("t", "uq", "a").Render(SqliteProvider.Instance));
    }

    [Fact(DisplayName = "the plain add is reversible with the kind-checked inverse and the guarded add is unknown with none; the CreateTable text carries the clauses in call order on both providers")]
    public void Classification_and_text()
    {
        var plain = new AddConstraint("t", new UniqueDef("uq", Cols("a")));

        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(plain));
        Assert.Equal(new DropConstraint("t", "uq") { OnlyKind = CatalogConstraintKind.Unique }, MigrationOps.Inverse(plain));
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(plain with { IfNotExists = true }));
        Assert.Null(MigrationOps.Inverse(plain with { IfNotExists = true }));
        foreach (var provider in Providers)
            Assert.EndsWith(
                ", PRIMARY KEY (\"b\", \"a\"), CONSTRAINT \"uq\" UNIQUE (\"b\", \"a\"))",
                Assert.Single(Builder(provider).CreateTable("t", t => t
                    .Column("a", ColumnType.Int32, nullable: false).Column("b", ColumnType.Int32, nullable: false).PrimaryKey("b", "a").Unique("uq", "b", "a")).Render(provider)),
                StringComparison.Ordinal);
    }
}
