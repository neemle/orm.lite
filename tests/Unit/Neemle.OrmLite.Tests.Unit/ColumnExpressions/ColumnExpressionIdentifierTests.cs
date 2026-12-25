using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 F-03: PostgreSQL keeps the first 63 bytes of a name, so a column the filter of an index names with more than that
// would address another column that starts with the same bytes. The builder is database-neutral and refuses nothing by
// length itself; the migration refuses by the provider's own limit, counted in UTF-8 bytes, with the named error the
// operations that declare names raise. SQLite states no limit. The typed-statement path is held by ORML-376.
public sealed class ColumnExpressionIdentifierTests
{
    private static Node IndexOn(ColumnPredicate predicate) =>
        new CreateIndex("ix", "t", NodeList.Of([new ColumnRef("a")]), false, new Where(NodeList.Of([predicate.ToNode()])));

    private static ColumnPredicate Over(string column) => ColumnPredicate.IsNull(ColumnValue.Column(column));

    [Theory(DisplayName = "ORML-280 F-03 a filter column of more than 63 bytes is refused by name on PostgreSQL, counted in UTF-8 bytes")]
    [InlineData("ascii", 64)]
    [InlineData("two-byte", 64)]
    public void An_over_long_column_is_refused(string kind, int bytes)
    {
        var name = kind == "ascii" ? new string('c', bytes) : new string('é', bytes / 2);

        var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(IndexOn(Over(name)), PostgresProvider.Instance));

        Assert.Equal("column", refusal.Kind);
        Assert.Equal(name, refusal.Name);
        Assert.Equal(64, refusal.Bytes);
        Assert.Equal(63, refusal.Limit);
    }

    [Fact(DisplayName = "ORML-280 F-03 a name of exactly 63 bytes is accepted, in a nested predicate and in a JSON read too")]
    public void The_limit_itself_is_accepted_and_the_check_reaches_nested_terms()
    {
        var edge = new string('c', 63);
        DdlCompiler.Validate(IndexOn(Over(edge)), PostgresProvider.Instance);
        DdlCompiler.Validate(IndexOn(Over(new string('é', 31) + "x")), PostgresProvider.Instance);

        var nested = ColumnPredicate.And(Over("a"), !ColumnPredicate.Equal(ColumnValue.Lower(ColumnValue.Column(new string('d', 64))), ColumnValue.Text("x")));
        Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(IndexOn(nested), PostgresProvider.Instance));

        var json = ColumnPredicate.Equal(ColumnValue.JsonKeyValue(new string('j', 64), new JsonKey("k")), ColumnValue.Text("x"));
        Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(IndexOn(json), PostgresProvider.Instance));
    }

    [Fact(DisplayName = "ORML-280 F-03 SQLite states no identifier limit, and PostgreSQL holds the column of an index without a filter to it (ORML-407)")]
    public void SQLite_has_no_limit()
    {
        DdlCompiler.Validate(IndexOn(Over(new string('c', 200))), SqliteProvider.Instance);
        var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(
            new CreateIndex("ix", "t", NodeList.Of([new ColumnRef(new string('c', 64))])), PostgresProvider.Instance));
        Assert.Equal("column", refusal.Kind);
        DdlCompiler.Validate(
            new CreateIndex("ix", "t", NodeList.Of([new ColumnRef(new string('c', 63))])), PostgresProvider.Instance);
    }
}
