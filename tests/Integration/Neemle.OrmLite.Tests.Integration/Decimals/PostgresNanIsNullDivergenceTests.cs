using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

// ORML-528 on the Integration tier: the divergence the docs state for a JSON string member that reads as NaN. SQLite
// reads NaN as missing (it is no number there), so IsNull(member) selects the row; PostgreSQL reads NaN as a number, so
// IsNull selects only the row that has no such member. Each half asserts its own engine's rows, written by hand: this
// is not a parity test, the two engines differ on purpose. Row 1 is the member "NaN", row 2 the number 5, row 3 has no
// member n.
public sealed class PostgresNanIsNullDivergenceTests
{
    private sealed class Docs : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("nan_doc", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"))
            .InsertData(
                "nan_doc", ["id", "doc"], [[1L, "{\"n\": \"NaN\"}"], [2L, "{\"n\": \"5\"}"], [3L, "{\"m\": 1}"]]);
    }

    private static readonly MigrationContribution Table =
        MigrationContribution.For<Docs>("0001_nan_doc", Reversibility.Reversible, overridesDown: false);

    private static async Task<List<long>> MissingAsync(OrmContext db)
    {
        await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Table]);
        var member = ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number);
        var select = new Select(
            [new ColumnRef("id")],
            new TableRef("nan_doc"),
            new Where(NodeList.Of([ColumnPredicate.IsNull(member).ToNode()])),
            new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
        return [.. await db.RowsAsync(select, r => r.GetInt64(0))];
    }

    [Fact(DisplayName = "ORML-528 on SQLite NaN reads as missing: IsNull selects it and the row with no member")]
    public async Task On_sqlite_a_NaN_member_is_null()
    {
        SqliteProviderFactory.Register();
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("nan.db") };
        await using var lite = await OrmLite.OpenAsync(options);

        Assert.Equal([1L, 3L], await MissingAsync(lite));
    }

    [SkippableFact(DisplayName = "ORML-528 on PostgreSQL NaN is a number: IsNull selects only the row with no member")]
    public async Task On_postgres_a_NaN_member_is_a_number()
    {
        PostgresProviderFactory.Register();
        var server = PostgresServer.Require();
        await using (server)
        {
            var database = await server.CreateDatabaseAsync();
            await using var pg = await OrmLite.OpenAsync(
                new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });

            Assert.Equal([3L], await MissingAsync(pg));
        }

        NpgsqlConnection.ClearAllPools();
    }
}
