// Provenance (ORML-155, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constants with
// their use. All four tests are HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: the eponymous-table
// case is a pre-existing defect routed to ORML-365; the other three are introduced by the ORML-155 probe and routed to ORML-366
// (passing needs an amendment of the probe text pinned by the ORML-155 Architecture Decision).
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using SQLitePCL;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class AnalyzeProbeResolutionAttackTests
{
    private const string HeldEponymous = "HELD (section 803.8): ORML-365 owes a table check that cannot resolve an eponymous "
        + "virtual table (ORML-155 FULL round 1, finding L1).";

    private const string HeldReads = "HELD (section 803.8): ORML-366 owes a table check that does not require the target "
        + "to be queryable (ORML-155 FULL round 1, finding L3).";

    // L1: MAJOR, PRE-EXISTING. HEAD still analyzes b's json_each index.
    [Fact(Skip = HeldEponymous)]
    public async Task Eponymous_virtual_table_must_not_validate_an_index_target()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("""
            CREATE TABLE b(w TEXT);
            INSERT INTO b VALUES ('x'), ('y');
            CREATE INDEX json_each ON b(w);
            ANALYZE main;
            DELETE FROM sqlite_stat1;
            """);

        Assert.Equal(0L, await db.LongAsync("""
            SELECT count(*) FROM sqlite_schema
            WHERE name = 'json_each' AND type IN ('table', 'view')
            """));

        var error = await Record.ExceptionAsync(() =>
            db.Maintenance.AnalyzeAsync(
                new AnalyzeRequest { Table = Sql.Table("json_each") }));

        // HEAD fails here: actual row is b|json_each|2 1.
        Assert.Empty(await db.DumpAsync("""
            SELECT tbl, idx, stat FROM sqlite_stat1 WHERE tbl = 'b'
            """));

        var native = Assert.IsType<SqliteException>(error);
        Assert.Contains("no such table", native.Message, StringComparison.Ordinal);
        Assert.Empty(db.Sink.Maintenance);
    }

    // L3: MINOR, INTRODUCED. Native ANALYZE accepts this existing view.
    [Fact(Skip = HeldReads)]
    public async Task Existing_broken_view_must_keep_native_analyze_behavior()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE VIEW v AS SELECT * FROM absent");

        // Control: this is precisely the command executed by HEAD^.
        await db.ExecAsync("ANALYZE main.\"v\"");

        // HEAD throws "no such table: main.absent" from its new probe.
        await db.Maintenance.AnalyzeAsync(
            new AnalyzeRequest { Table = Sql.Table("v") });

        Assert.Equal("ANALYZE main.\"v\"",
            Assert.Single(db.Sink.Maintenance).Text);
    }

    // L3: MINOR, INTRODUCED. Manufacture the schema state of a database
    // whose virtual-table module is unavailable, entirely in the helper file.
    [Fact(Skip = HeldReads)]
    public async Task Existing_virtual_table_must_not_require_its_module()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var version = await db.LongAsync("PRAGMA schema_version");

        await db.ExecAsync("""
            PRAGMA writable_schema = ON;
            INSERT INTO sqlite_schema(type, name, tbl_name, rootpage, sql)
            VALUES (
                'table', 'v', 'v', 0,
                'CREATE VIRTUAL TABLE v USING attack_missing_module'
            );
            PRAGMA writable_schema = OFF;
            """);
        await db.ExecAsync(FormattableString.Invariant(
            $"PRAGMA schema_version = {version + 1}"));

        Assert.Equal(1L, await db.LongAsync("""
            SELECT count(*) FROM sqlite_schema
            WHERE type = 'table' AND name = 'v'
            """));

        // Control: native ANALYZE does not need to connect this module.
        await db.ExecAsync("ANALYZE main.\"v\"");

        // HEAD throws "no such module: attack_missing_module".
        await db.Maintenance.AnalyzeAsync(
            new AnalyzeRequest { Table = Sql.Table("v") });

        Assert.Equal("ANALYZE main.\"v\"",
            Assert.Single(db.Sink.Maintenance).Text);
    }

    // L3: MINOR, INTRODUCED. Permit ANALYZE but deny SQLITE_READ of a.
    // Reads of sqlite_schema/sqlite_stat1 remain permitted.
    [Fact(Skip = HeldReads)]
    public async Task Analyze_permission_must_not_require_select_permission()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("""
            CREATE TABLE a(w INTEGER);
            INSERT INTO a VALUES (1), (2);
            """);
        await using var source = new ReadDeniedSource(db);
        await using var context = new OrmContext(source, SqliteProvider.Instance);

        // Control on a connection with the identical authorizer installed.
        await using (var control = await source.OpenConnectionAsync())
        {
            await Sql.ExecAsync(control, "ANALYZE main.\"a\"");
        }
        await db.ExecAsync("DELETE FROM sqlite_stat1");

        // HEAD's SELECT probe is denied; HEAD^'s ANALYZE is authorized.
        await context.Maintenance.AnalyzeAsync(
            new AnalyzeRequest { Table = Sql.Table("a") });

        Assert.Equal(new[] { "a||2" }, await db.DumpAsync("""
            SELECT tbl, idx, stat FROM sqlite_stat1 WHERE tbl = 'a'
            """));
    }

    private sealed class ReadDeniedSource(SqliteDatabase db) : DbDataSource
    {
        public override string ConnectionString => db.Raw;

        protected override DbConnection CreateDbConnection() =>
            throw new NotSupportedException("Use OpenConnectionAsync.");

        protected override async ValueTask<DbConnection> OpenDbConnectionAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var connection = await db.RawAsync();
            try
            {
                strdelegate_authorizer authorizer =
                    (_, action, table, column, schema, origin) =>
                        action == raw.SQLITE_READ && table == "a"
                            ? raw.SQLITE_DENY
                            : raw.SQLITE_OK;

                Assert.Equal(raw.SQLITE_OK,
                    raw.sqlite3_set_authorizer(
                        connection.Handle!, authorizer, this));
                return connection;
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }
    }
}
