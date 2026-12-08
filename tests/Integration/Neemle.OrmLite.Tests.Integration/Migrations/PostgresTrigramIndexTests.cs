using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-440: trigram indexes are CREATED, listed, used and dropped on a real PostgreSQL that has pg_trgm. The server
// is the postgres-ext service of tests/compose.yaml, the official postgres image (ORMLITE_TEST_POSTGRES_EXT); the
// other classes run on neemle/pg.lite, which has no pg_trgm. Trigram_without_extension_on_postgres of
// PostgresJsonKeyIndexTests proves the REFUSAL on that server; this class proves the CREATION on this one. Every fact
// starts with two steps: the server lists pg_trgm as available (the proof that the image has it, so a server pointed
// at the wrong image fails here and not later), and its fresh database gets the extension before the migration runs.
// The oracle is the server: that an index exists, its access method and its operator classes come from the catalog,
// its use from the plan, and the row counts from the rows written below, each probe matching exactly the rows counted
// by hand. Not claimed: no locale-dependent or non-ASCII trigram extraction, no behaviour of a collation other than
// C (the alpine image's libc has no locale data), no performance.
public sealed class PostgresTrigramIndexTests
{
    private static readonly IndexMethod Trigram = IndexMethod.Inverted(InvertedOperatorClass.TrigramText);

    // Three rows, written once: a probe of three or more characters (fewer yield no trigrams) matches one of them.
    private const string Rows = "INSERT INTO notes (id, x, doc) VALUES "
        + "(1, 'alphabet soup', '{\"k\":\"zebra crossing\"}'), "
        + "(2, 'beta gamma', '{\"k\":\"yak shaving\"}'), "
        + "(3, 'Delta Force', '{\"k\":\"walrus\"}')";

    // Each index with the read it serves, as the server must plan it. The collated index serves a read that says the
    // same collation: an index with collation C is not applicable to a read in the column's own collation.
    private static readonly (string Index, string Where)[] Probes =
    [
        ("ix_notes_plain", "x LIKE '%phab%'"),
        ("ix_notes_lower", "lower(x) LIKE '%delta%'"),
        ("ix_notes_key", "(doc ->> 'k') LIKE '%ebra%'"),
        ("ix_notes_c", "x COLLATE \"C\" LIKE '%amm%'"),
    ];

    // The table is a unit of its own, so that the revert of the index unit is a DropIndex and nothing else: a revert
    // that also dropped the table would drop its indexes with it and hide a missing DropIndex.
    private sealed class NotesTable : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("notes", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("x", ColumnType.Text)
                .Column("doc", ColumnType.Json));
    }

    private sealed class FourIndexes : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateIndex("ix_notes_plain", "notes", Trigram, "x")
            .CreateIndex("ix_notes_lower", "notes", Trigram, IndexTerm.LowerOf("x"))
            .CreateIndex("ix_notes_key", "notes", Trigram, IndexTerm.JsonKeyOf("doc", "k"))
            .CreateIndex("ix_notes_c", "notes", Trigram, IndexTerm.Asc("x").Collate("C"));
    }

    private sealed class TwoTerms : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateIndex("ix_notes_two", "notes", Trigram, IndexTerm.LowerOf("x"), IndexTerm.JsonKeyOf("doc", "k"));
    }

    private sealed class DescUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("notes", t => t.Column("x", ColumnType.Text))
            .CreateIndex("ix_notes_desc", "notes", Trigram, IndexTerm.Desc("x"));
    }

    private sealed class NullsFirstUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("notes", t => t.Column("x", ColumnType.Text))
            .CreateIndex("ix_notes_nulls_first", "notes", Trigram, IndexTerm.Asc("x").NullsFirst());
    }

    private sealed class NullsLastUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("notes", t => t.Column("x", ColumnType.Text))
            .CreateIndex("ix_notes_nulls_last", "notes", Trigram, IndexTerm.Asc("x").NullsLast());
    }

    [SkippableFact(DisplayName = "ORML-440 plain, lowered, JSON-key and collated trigram indexes are created with "
        + "gin_trgm_ops, used by a LIKE read and dropped by the revert")]
    public async Task Single_term_trigram_indexes_on_postgres()
    {
        await using var server = PostgresServer.RequireWithContrib();
        var connection = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(connection);
        var scenario = await WithExtensionAsync(source, connection);
        var table = Unit<NotesTable>("0001_notes");
        var unit = Unit<FourIndexes>("0002_trigram");

        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, [table, unit]);
        await PostgresServer.ExecAsync(connection, Rows);

        foreach (var (index, where) in Probes)
        {
            Assert.Equal(1L, await scenario.ScalarAsync(TrigramKeys(index, 1)));
            Assert.Contains(index, await scenario.PlanAsync("SELECT id FROM notes WHERE " + where));
            Assert.Equal(1L, await Count(scenario, "notes WHERE " + where));
        }
        await MigrationRunner.RevertAsync(source, PostgresProvider.Instance, unit);

        Assert.Equal(0L, await Count(scenario, "pg_indexes WHERE indexname LIKE 'ix_notes_%'"));
        Assert.Equal(3L, await Count(scenario, "notes"));
    }

    [SkippableFact(DisplayName = "ORML-440 a trigram index of two terms has two gin_trgm_ops keys, a read of either "
        + "term uses it, and the revert drops it")]
    public async Task Two_term_trigram_index_on_postgres()
    {
        await using var server = PostgresServer.RequireWithContrib();
        var connection = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(connection);
        var scenario = await WithExtensionAsync(source, connection);
        var table = Unit<NotesTable>("0001_notes");
        var unit = Unit<TwoTerms>("0002_two");

        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, [table, unit]);
        await PostgresServer.ExecAsync(connection, Rows);

        Assert.Equal(1L, await scenario.ScalarAsync(TrigramKeys("ix_notes_two", 2)));
        foreach (var where in new[] { "lower(x) LIKE '%delta%'", "(doc ->> 'k') LIKE '%ebra%'" })
        {
            Assert.Contains("ix_notes_two", await scenario.PlanAsync("SELECT id FROM notes WHERE " + where));
            Assert.Equal(1L, await Count(scenario, "notes WHERE " + where));
        }
        await MigrationRunner.RevertAsync(source, PostgresProvider.Instance, unit);

        Assert.Equal(0L, await Count(scenario, "pg_indexes WHERE indexname = 'ix_notes_two'"));
        Assert.Equal(3L, await Count(scenario, "notes"));
    }

    [SkippableFact(DisplayName = "ORML-440 DESC on a trigram term is refused by the server in its own words and the "
        + "unit rolls back")]
    public async Task Descending_trigram_term_is_refused_on_postgres() =>
        await RefusedAsync<DescUnit>("0001_desc", "ASC/DESC");

    [SkippableFact(DisplayName = "ORML-440 NULLS FIRST on a trigram term is refused by the server in its own words and "
        + "the unit rolls back")]
    public async Task Nulls_first_trigram_term_is_refused_on_postgres() =>
        await RefusedAsync<NullsFirstUnit>("0001_nulls_first", "NULLS FIRST/LAST");

    [SkippableFact(DisplayName = "ORML-440 NULLS LAST on a trigram term is refused by the server in its own words and "
        + "the unit rolls back")]
    public async Task Nulls_last_trigram_term_is_refused_on_postgres() =>
        await RefusedAsync<NullsLastUnit>("0001_nulls_last", "NULLS FIRST/LAST");

    // The two steps every fact starts with; the scenario is the library's own reader of the catalog and the plan.
    private static async Task<JsonKeyIndexScenario> WithExtensionAsync(NpgsqlDataSource source, string connection)
    {
        var scenario = new JsonKeyIndexScenario(source, PostgresProvider.Instance, sqlite: false);
        Assert.Equal(1L, await Count(scenario, "pg_available_extensions WHERE name = 'pg_trgm'"));
        await PostgresServer.ExecAsync(connection, "CREATE EXTENSION IF NOT EXISTS pg_trgm");
        return scenario;
    }

    private static MigrationContribution Unit<T>(string version) where T : Migration, new() =>
        MigrationContribution.For<T>(version, Reversibility.Reversible, overridesDown: false);

    private static Task<long> Count(JsonKeyIndexScenario scenario, string from) =>
        scenario.ScalarAsync("SELECT count(*) FROM " + from);

    // 1 when the index exists, is valid, is a gin index and has exactly `keys` key columns that all use gin_trgm_ops.
    private static string TrigramKeys(string index, int keys) =>
        "SELECT count(*) FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_am a ON a.oid = c.relam "
        + "WHERE c.relname = '" + index + "' AND a.amname = 'gin' AND i.indisvalid AND i.indnkeyatts = " + keys
        + " AND (SELECT count(*) FROM unnest(i.indclass::oid[]) AS k JOIN pg_opclass o ON o.oid = k "
        + "WHERE o.opcname = 'gin_trgm_ops') = " + keys;

    private static async Task RefusedAsync<T>(string version, string words) where T : Migration, new()
    {
        await using var server = PostgresServer.RequireWithContrib();
        var connection = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(connection);
        var scenario = await WithExtensionAsync(source, connection);

        var refusal = await Record.ExceptionAsync(
            () => MigrationRunner.RunAsync(source, PostgresProvider.Instance, [Unit<T>(version)]));

        var error = Assert.IsType<PostgresException>(ServerError(refusal));
        Assert.Equal("0A000", error.SqlState);
        Assert.Contains("access method \"gin\"", error.MessageText);
        Assert.Contains(words, error.MessageText);
        var absent = Assert.IsType<PostgresException>(
            ServerError(await Record.ExceptionAsync(() => Count(scenario, "notes"))));
        Assert.Equal("42P01", absent.SqlState);
        Assert.Equal(0L, await Count(scenario, "schema_migrations WHERE version = '" + version + "'"));
    }

    private static Exception? ServerError(Exception? error)
    {
        for (var e = error; e is not null; e = e.InnerException)
            if (e is PostgresException) return e;
        return error;
    }
}
