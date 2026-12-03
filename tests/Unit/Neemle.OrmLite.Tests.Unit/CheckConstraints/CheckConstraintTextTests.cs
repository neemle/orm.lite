using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.CheckConstraints;

// ORML-281 on the Unit tier: the text each provider writes for the CHECK clauses (golden), that the library's own inline CHECKs
// of SQLite are kept, that the guarded add and every drop have the statements the design says, and the SQLite dispositions.
public sealed class CheckConstraintTextTests
{
    private static string Create(ISqlProvider provider, Action<TableBuilder> build) =>
        Assert.Single(new MigrationBuilder(provider).CreateTable("t", build).Render(provider));

    private static IEnumerable<ISqlProvider> Providers => [PostgresProvider.Instance, SqliteProvider.Instance];

    private static ColumnPredicate Positive(string column) =>
        ColumnPredicate.Greater(ColumnValue.Column(column), ColumnValue.Integer(0));

    [Fact(DisplayName = "Check writes CONSTRAINT <name> CHECK (<predicate>) after the columns in call order, on both providers")]
    public void Table_level_text()
    {
        foreach (var provider in Providers)
        {
            var text = Create(provider, t => t
                .Column("a", ColumnType.Int32)
                .Column("b", ColumnType.Int32)
                .Check("ck_b", Positive("b"))
                .Check("ck_a", Positive("a")));

            Assert.EndsWith(", CONSTRAINT \"ck_b\" CHECK (\"b\" > 0), CONSTRAINT \"ck_a\" CHECK (\"a\" > 0))", text, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "ColumnCheck writes the clause after the column's other clauses (NOT NULL, DEFAULT) and before the next column, on both providers")]
    public void Column_level_text()
    {
        foreach (var provider in Providers)
        {
            var text = Create(provider, t => t
                .Column("a", ColumnType.Int32, nullable: false, defaultValue: new IntLit(1))
                .Column("b", ColumnType.Int32)
                .ColumnCheck("a", "ck_a", Positive("a")));

            Assert.Contains("\"a\" ", text, StringComparison.Ordinal);
            Assert.Contains("NOT NULL DEFAULT 1 CONSTRAINT \"ck_a\" CHECK (\"a\" > 0), \"b\" ", text, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "SQLite keeps the library's own unnamed inline CHECKs (JSON validity, decimal fit, int-range identity) and writes the column check after them")]
    public void Sqlite_keeps_its_own_inline_checks()
    {
        var text = Create(SqliteProvider.Instance, t => t
            .JsonbColumn("doc", nullable: false)
            .ColumnCheck("doc", "ck_doc", ColumnPredicate.IsNotNull(ColumnValue.Column("doc"))));
        var money = Create(SqliteProvider.Instance, t => t
            .DecimalColumn("price", 12, 2)
            .ColumnCheck("price", "ck_price", ColumnPredicate.GreaterOrEqual(ColumnValue.Column("price"), ColumnValue.Decimal(0m))));
        var identity = Assert.Single(DdlCompiler.Render(
            [new CreateTable("t", [new ColumnDef("id", new TypeRef(ColumnType.Int32), false, true) { Generated = true, Check = new CheckDef("ck_id", new Compare(CompareOp.Greater, new ColumnRef("id"), new IntLit(0))) }])],
            SqliteProvider.Instance));

        Assert.Contains("\"doc\" text CHECK (json_valid(\"doc\")) NOT NULL DEFAULT '{}' CONSTRAINT \"ck_doc\" CHECK (\"doc\" IS NOT NULL)", text, StringComparison.Ordinal);
        Assert.Contains("CHECK (orm_decimal_fits(\"price\", 12, 2)) CONSTRAINT \"ck_price\" CHECK (CAST(\"price\" AS text) COLLATE orm_decimal >= '0')", money, StringComparison.Ordinal);
        Assert.Contains("<= 2147483647) CONSTRAINT \"ck_id\" CHECK (\"id\" > 0)", identity, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a decimal literal is unquoted on PostgreSQL and a quoted text on SQLite, and a hostile name or text is quoted or escaped")]
    public void Literals_and_hostile_names()
    {
        var pg = Assert.Single(new MigrationBuilder(PostgresProvider.Instance)
            .AddCheckConstraint("ta\"ble", "c\"k; DROP TABLE x; --", ColumnPredicate.Equal(ColumnValue.Column("c\"d"), ColumnValue.Text("it's")))
            .Render(PostgresProvider.Instance));
        var money = Create(PostgresProvider.Instance, t => t
            .DecimalColumn("price", 12, 2)
            .Check("ck", ColumnPredicate.Equal(ColumnValue.Column("price"), ColumnValue.Decimal(1.5m))));
        var lite = Create(SqliteProvider.Instance, t => t
            .DecimalColumn("price", 12, 2)
            .Check("ck", ColumnPredicate.Equal(ColumnValue.Column("price"), ColumnValue.Decimal(1.5m))));

        Assert.Equal("ALTER TABLE \"ta\"\"ble\" ADD CONSTRAINT \"c\"\"k; DROP TABLE x; --\" CHECK (\"c\"\"d\" = 'it''s')", pg);
        Assert.Contains("CHECK (\"price\" = 1.5)", money, StringComparison.Ordinal);
        Assert.Contains("CHECK (CAST(\"price\" AS text) COLLATE orm_decimal = '1.5')", lite, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PostgreSQL writes the add as ALTER TABLE ... ADD CONSTRAINT ... CHECK (...) and the drops as DROP CONSTRAINT [IF EXISTS]")]
    public void Postgres_add_and_drop_text()
    {
        var add = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).AddCheckConstraint("child", "ck", Positive("a")).Render(PostgresProvider.Instance));
        var drop = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).DropCheckConstraint("child", "ck").Render(PostgresProvider.Instance));
        var guarded = Assert.Single(new MigrationBuilder(PostgresProvider.Instance).DropCheckConstraint("child", "ck", true).Render(PostgresProvider.Instance));

        Assert.Equal("ALTER TABLE \"child\" ADD CONSTRAINT \"ck\" CHECK (\"a\" > 0)", add);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"ck\"", drop);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT IF EXISTS \"ck\"", guarded);
    }

    [Fact(DisplayName = "the guarded add has no static statement: Render and Compile refuse it by name on PostgreSQL, naming MigrationRunner")]
    public void Guarded_add_has_no_static_statement()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).AddCheckConstraint("t", "ck", Positive("a"), ifNotExists: true);

        var render = Assert.Throws<NotSupportedException>(() => builder.Render(PostgresProvider.Instance));
        var compile = Assert.Throws<NotSupportedException>(() => DdlCompiler.Compile(builder.Nodes[0], PostgresProvider.Instance));

        foreach (var refusal in new[] { render, compile })
        {
            Assert.Contains("AddConstraint with IfNotExists", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("MigrationRunner", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "SQLite plans the add and the drop against its catalogue and has no static statement: Render refuses by name")]
    public void Sqlite_is_planned()
    {
        var add = new MigrationBuilder(SqliteProvider.Instance).AddCheckConstraint("t", "ck", Positive("a"));
        var guarded = new MigrationBuilder(SqliteProvider.Instance).AddCheckConstraint("t", "ck", Positive("a"), true);
        var drop = new MigrationBuilder(SqliteProvider.Instance).DropCheckConstraint("t", "ck");

        Assert.Contains("AddConstraint is planned against the live catalog by provider 'sqlite'", Assert.Throws<NotSupportedException>(() => add.Render(SqliteProvider.Instance)).Message, StringComparison.Ordinal);
        Assert.Contains("AddConstraint is planned", Assert.Throws<NotSupportedException>(() => guarded.Render(SqliteProvider.Instance)).Message, StringComparison.Ordinal);
        Assert.Contains("DropConstraint is planned", Assert.Throws<NotSupportedException>(() => drop.Render(SqliteProvider.Instance)).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the SQLite dispositions say what the new nodes are: CheckDef is a statement, AddConstraint over a check is planned and may rebuild, and a column with a check is not natively addable")]
    public void Sqlite_dispositions()
    {
        var check = new CheckDef("ck", new Compare(CompareOp.Greater, new ColumnRef("a"), new IntLit(0)));
        var add = new AddConstraint("t", check);
        var plain = new ColumnDef("c", new TypeRef(ColumnType.Int32));
        var constrained = plain with { Check = check };

        Assert.Equal(Disposition.Statement, SqliteDispositions.Of(check));
        Assert.Equal(Disposition.Planned, SqliteDispositions.Of(add));
        Assert.True(SqliteDispositions.MayRebuild(add));
        Assert.Throws<NotSupportedException>(() => SqliteLowering.Lower(add));
        Assert.True(SqliteDispositions.NativeAddable(plain));
        Assert.False(SqliteDispositions.NativeAddable(constrained));
        Assert.True(SqliteDispositions.MayRebuild(new AddColumn("t", constrained)));
        Assert.False(SqliteDispositions.MayRebuild(new AddColumn("t", plain)));
    }

    [Fact(DisplayName = "a hand-built AddColumn whose column carries a check is one ADD COLUMN on PostgreSQL with the clause last")]
    public void Postgres_add_column_with_a_check()
    {
        var column = new ColumnDef("c", new TypeRef(ColumnType.Int32)) { Check = new CheckDef("ck", new Compare(CompareOp.Greater, new ColumnRef("c"), new IntLit(0))) };

        var text = Assert.Single(DdlCompiler.Render([new AddColumn("t", column)], PostgresProvider.Instance));

        Assert.EndsWith("CONSTRAINT \"ck\" CHECK (\"c\" > 0)", text, StringComparison.Ordinal);
    }
}
