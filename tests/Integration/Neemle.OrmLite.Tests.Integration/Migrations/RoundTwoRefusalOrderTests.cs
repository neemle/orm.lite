// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header and the using of the Nodes namespace.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round two, Security (D), real SQLite and PostgreSQL: a run with several pending versions where a later unit holds a refused
// index. Validation of every pending unit runs before any unit does, so the earlier tables are absent.
public sealed class RoundTwoRefusalOrderTests
{
    private sealed class Earlier : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateTable("earlier", t => t.Column("id", ColumnType.Int64, false, true));
    }

    private sealed class Other : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateTable("other", t => t.Column("id", ColumnType.Int64, false, true));
    }

    private sealed class InvertedLate : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("late", t => t.Column("id", ColumnType.Int64, false, true).Column("doc", ColumnType.Text))
            .CreateIndex("ix_late", "late", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), "doc");
    }

    private sealed class NumberLate : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("late", t => t.Column("id", ColumnType.Int64, false, true).Column("doc", ColumnType.Json))
            .CreateIndex("ix_late", "late", IndexTerm.JsonKeyOf("doc", "size", JsonValueOrder.Number));
    }

    [Fact(DisplayName = "SQLite refuses the inverted unit before any pending version runs: no earlier or later table is created")]
    public async Task Sqlite_refuses_before_any_pending_version()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("round_two_refusal.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        MigrationContribution[] units =
        [
            MigrationContribution.For<Earlier>("0001_earlier", Reversibility.Reversible, overridesDown: false),
            MigrationContribution.For<InvertedLate>("0002_late", Reversibility.Reversible, overridesDown: false),
            MigrationContribution.For<Other>("0003_other", Reversibility.Reversible, overridesDown: false),
        ];

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, units));

        var error = Assert.IsType<CapabilityNotSupportedException>(refusal);
        Assert.Equal(Capability.InvertedIndex, error.Capability);
        Assert.Equal(0L, await ScalarAsync(source,
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name IN ('earlier', 'late', 'other')"));
    }

    [SkippableFact(DisplayName = "PostgreSQL refuses the typed JSON-key unit before any pending version runs: no earlier or later table is created")]
    public async Task Postgres_refuses_before_any_pending_version()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        MigrationContribution[] units =
        [
            MigrationContribution.For<Earlier>("0001_earlier", Reversibility.Reversible, overridesDown: false),
            MigrationContribution.For<NumberLate>("0002_late", Reversibility.Reversible, overridesDown: false),
            MigrationContribution.For<Other>("0003_other", Reversibility.Reversible, overridesDown: false),
        ];

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, PostgresProvider.Instance, units));

        var error = Assert.IsType<CapabilityNotSupportedException>(refusal);
        Assert.Equal(Capability.TypedJsonKeyIndex, error.Capability);
        Assert.Equal(0L, await ScalarAsync(source,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name IN ('earlier', 'late', 'other')"));
    }

    private static async Task<long> ScalarAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
