using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

// ORML-286 on the Unit tier: the text each provider writes for the new clauses (golden), that the builder's composite key is
// written exactly as the key of an entity, and that SQLite refuses a static render of the add by name (it is planned).
public sealed class UniqueConstraintTextTests
{
    private static string Create(ISqlProvider provider, Action<TableBuilder> build) =>
        Assert.Single(new MigrationBuilder(provider).CreateTable("t", build).Render(provider));

    private static IEnumerable<ISqlProvider> Providers => [PostgresProvider.Instance, SqliteProvider.Instance];

    [Fact(DisplayName = "PrimaryKey writes PRIMARY KEY over the columns in call order and Unique writes CONSTRAINT <name> UNIQUE over its columns in call order, after the columns")]
    public void Create_table_clauses()
    {
        foreach (var provider in Providers)
        {
            var text = Create(provider, t => t
                .Column("b", ColumnType.Int32, nullable: false)
                .Column("a", ColumnType.Int32, nullable: false)
                .PrimaryKey("b", "a")
                .Unique("uq_ab", "a", "b"));

            Assert.EndsWith(", PRIMARY KEY (\"b\", \"a\"), CONSTRAINT \"uq_ab\" UNIQUE (\"a\", \"b\"))", text, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "the CREATE TABLE of PrimaryKey(a, b) is, on both providers, the text EntityStatements writes for an entity composite key of the same columns")]
    public void Primary_key_text_equals_the_entity_baseline()
    {
        var entity = EntityDescriptor.Of("Row", "t", true)
            .Property("Tenant", "tenant", ColumnType.Int64, false, true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, false, false)
            .CompositeKey("Tenant", "Id");

        foreach (var provider in Providers)
        {
            var baseline = Assert.Single(DdlCompiler.Render(EntityStatements.CreateTables(entity), provider));
            var built = Create(provider, t => t
                .Column("tenant", ColumnType.Int64, nullable: false)
                .Column("id", ColumnType.Int64, nullable: false)
                .Column("note", ColumnType.Text, nullable: false, defaultValue: new StringLit(""))
                .PrimaryKey("tenant", "id"));

            Assert.Equal(baseline, built);
        }
    }

    [Fact(DisplayName = "an order other than the declaration order is written as given: PrimaryKey(b, a) is not sorted")]
    public void Key_order_is_call_order()
    {
        var text = Create(PostgresProvider.Instance, t => t
            .Column("a", ColumnType.Int32, nullable: false).Column("b", ColumnType.Int32, nullable: false).PrimaryKey("b", "a"));

        Assert.Contains("PRIMARY KEY (\"b\", \"a\")", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PostgreSQL writes the add as ALTER TABLE ... ADD CONSTRAINT ... UNIQUE (...) with the columns in call order, and quotes hostile names")]
    public void Postgres_add_text()
    {
        var plain = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).AddUniqueConstraint("child", "uq", ["b", "a"]).Render(PostgresProvider.Instance));
        var hostile = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).AddUniqueConstraint("ch\"ild", "u\"; DROP TABLE x; --", "c\"d").Render(PostgresProvider.Instance));

        Assert.Equal("ALTER TABLE \"child\" ADD CONSTRAINT \"uq\" UNIQUE (\"b\", \"a\")", plain);
        Assert.Equal("ALTER TABLE \"ch\"\"ild\" ADD CONSTRAINT \"u\"\"; DROP TABLE x; --\" UNIQUE (\"c\"\"d\")", hostile);
    }

    [Fact(DisplayName = "the guarded add has no static statement: Render and Compile refuse it by name on PostgreSQL and on the standard serializer, naming MigrationRunner")]
    public void Guarded_add_has_no_static_statement()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).AddUniqueConstraint("t", "uq", "a", ifNotExists: true);

        var render = Assert.Throws<NotSupportedException>(() => builder.Render(PostgresProvider.Instance));
        var compile = Assert.Throws<NotSupportedException>(() => DdlCompiler.Compile(builder.Nodes[0], PostgresProvider.Instance));

        foreach (var refusal in new[] { render, compile })
        {
            Assert.Contains("AddConstraint with IfNotExists", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("MigrationRunner", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "SQLite plans the add against its catalogue and has no static statement for it, guarded or not: Render refuses by name")]
    public void Sqlite_add_is_planned()
    {
        foreach (var guarded in new[] { false, true })
        {
            var builder = new MigrationBuilder(SqliteProvider.Instance).AddUniqueConstraint("t", "uq", "a", guarded);

            var refusal = Assert.Throws<NotSupportedException>(() => builder.Render(SqliteProvider.Instance));

            Assert.Contains("AddConstraint is planned against the live catalog by provider 'sqlite'", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "the SQLite dispositions say what the new nodes are: UniqueDef is a statement, AddConstraint is planned and may rebuild, in a script too")]
    public void Sqlite_dispositions()
    {
        var unique = new UniqueDef("uq", [new ColumnRef("a")]);
        var add = new AddConstraint("t", unique);

        Assert.Equal(Disposition.Statement, SqliteDispositions.Of(unique));
        Assert.Equal(Disposition.Planned, SqliteDispositions.Of(add));
        Assert.Throws<NotSupportedException>(() => SqliteLowering.Lower(add));
    }
}
