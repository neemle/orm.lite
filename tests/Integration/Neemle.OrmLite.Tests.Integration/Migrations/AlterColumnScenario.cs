using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-282 on a real engine: the column changes a host writes with MigrationBuilder.AlterColumn, run by the runner on a
// populated table and read back through the engine's own catalogue. The two engine classes pass in only what differs
// between them: how to connect and where each catalogue keeps a column's declared type and an index. Every body here
// runs on SQLite (a table rebuild) and on PostgreSQL (one native statement) unchanged.
internal sealed class AlterColumnScenario(
    DbDataSource source,
    ISqlProvider provider,
    string typeQuery,
    string indexQuery,
    string? foreignKeyCheck)
{
    private bool Postgres => provider.Id == "postgres";

    private static readonly Guid First = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static readonly Guid Second = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private int _version;

    private MigrationContribution Contribution(Action<MigrationBuilder> up, Action<MigrationBuilder>? down = null)
    {
        var builder = new MigrationBuilder(provider);
        up(builder);
        return MigrationContribution.Of(
            "9" + (++_version).ToString("D3", CultureInfo.InvariantCulture) + "_alter",
            down is null ? Reversibility.Irreversible : Reversibility.Reversible,
            builder.Nodes,
            down);
    }

    private Task RunAsync(Action<MigrationBuilder> up) => MigrationRunner.RunAsync(source, provider, [Contribution(up)]);

    private Task AlterAsync(string table, string column, Action<ColumnAlteration> change) =>
        RunAsync(b => b.AlterColumn(table, column, change));

    private async Task<Exception> RefusedAsync(Action<MigrationBuilder> up)
    {
        var refusal = await Record.ExceptionAsync(() => RunAsync(up));
        Assert.NotNull(refusal);
        return refusal;
    }

    // ---- the populated table every per-facet change runs on

    private async Task CreateItemsAsync()
    {
        await RunAsync(b => b
            .CreateTable("items", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("qty", ColumnType.Int32, false, false, Defaults.Number(7))
                .Column("label", ColumnType.Text, true)
                .DecimalColumn("price", 10, 2)
                .Column("score", ColumnType.Int32)
                .Column("code", ColumnType.Int32)
                .Column("big", ColumnType.Int64)
                .Column("ext", ColumnType.Uuid))
            .CreateIndex("ix_items_qty", "items", "qty")
            .InsertData(
                "items", ["id", "qty", "label", "price", "score", "code", "big", "ext"],
                [1L, 3, "a", 12.5m, 4, 5, 6L, First],
                [2L, 4, "b", 7m, 8, 9, 10L, Second]));
    }

    public async Task PerFacetAsync()
    {
        await CreateItemsAsync();

        await AlterAsync("items", "qty", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64));
        Assert.Equal(Postgres ? "bigint" : "integer", await TypeAsync("items", "qty"));
        Assert.Equal([3L, 4L], (await ColumnAsync("SELECT qty FROM items ORDER BY id")).Select(Long));
        Assert.Equal(1L, await CountAsync(string.Format(CultureInfo.InvariantCulture, indexQuery, "ix_items_qty")));
        await ExecAsync("INSERT INTO items (id) VALUES (100)");
        Assert.Equal(7L, Long(await ScalarAsync("SELECT qty FROM items WHERE id = 100")));
        await ExecAsync("DELETE FROM items WHERE id = 100");

        await AlterAsync("items", "label", c => c.SetDefault("none").SetNotNull());
        await ExecAsync("INSERT INTO items (id) VALUES (101)");
        Assert.Equal("none", await ScalarAsync("SELECT label FROM items WHERE id = 101"));
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO items (id, label) VALUES (102, NULL)")));
        await ExecAsync("DELETE FROM items WHERE id = 101");

        await AlterAsync("items", "label", c => c.DropDefault().DropNotNull());
        await ExecAsync("INSERT INTO items (id) VALUES (103)");
        Assert.True(await ScalarAsync("SELECT label FROM items WHERE id = 103") is null or DBNull);
        await ExecAsync("DELETE FROM items WHERE id = 103");

        await AlterAsync("items", "price", c => c.ChangeType(new TypeRef(ColumnType.Decimal, 10, 2), new TypeRef(ColumnType.Decimal, 12, 4)));
        Assert.Equal([12.5m, 7m], (await ColumnAsync("SELECT price FROM items ORDER BY id")).Select(Decimal));

        await AlterAsync("items", "score", c => c.ChangeType(ColumnType.Int32, ColumnType.Double));
        Assert.Equal(Postgres ? "double precision" : "real", await TypeAsync("items", "score"));
        Assert.Equal([4.0, 8.0], (await ColumnAsync("SELECT score FROM items ORDER BY id")).Select(v => Convert.ToDouble(v, CultureInfo.InvariantCulture)));

        await AlterAsync("items", "code", c => c.ChangeType(ColumnType.Int32, ColumnType.Text));
        Assert.Equal("text", await TypeAsync("items", "code"));
        Assert.Equal(["5", "9"], (await ColumnAsync("SELECT code FROM items ORDER BY id")).Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)));

        await AlterAsync("items", "big", c => c.ChangeType(ColumnType.Int64, ColumnType.Decimal).SetDefault(0));
        Assert.Equal([6m, 10m], (await ColumnAsync("SELECT big FROM items ORDER BY id")).Select(Decimal));

        await AlterAsync("items", "ext", c => c.ChangeType(ColumnType.Uuid, ColumnType.Text));
        Assert.Equal("text", await TypeAsync("items", "ext"));
        Assert.Equal(
            [First.ToString("D"), Second.ToString("D")],
            (await ColumnAsync("SELECT ext FROM items ORDER BY id")).Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)));

        await AlterAsync("items", "qty", c => c.ChangeType(ColumnType.Int64, ColumnType.Decimal).SetDefault(0).SetNotNull());
        await ExecAsync("INSERT INTO items (id) VALUES (104)");
        Assert.Equal(0m, Decimal(await ScalarAsync("SELECT qty FROM items WHERE id = 104")));
        Assert.Equal([3m, 4m], (await ColumnAsync("SELECT qty FROM items WHERE id < 100 ORDER BY id")).Select(Decimal));
        Assert.Equal(1L, await CountAsync(string.Format(CultureInfo.InvariantCulture, indexQuery, "ix_items_qty")));
    }

    // AC3 on SQLite and PostgreSQL: rows, an index, a trigger, foreign keys on both sides survive; later inserts honour
    // the new rule; the foreign keys of the database are consistent afterwards.
    public async Task PreservationAsync()
    {
        await RunAsync(b => b
            .CreateTable("owners", t => t.Column("id", ColumnType.Int64, false, true))
            .CreateTable("things", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("owner_id", ColumnType.Int64, false)
                .Column("qty", ColumnType.Int32)
                .Column("note", ColumnType.Text))
            .CreateTable("things_log", t => t.Column("thing_id", ColumnType.Int64, false))
            .CreateTable("parts", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("thing_id", ColumnType.Int64, false))
            .AddForeignKey("fk_things_owner", "things", "owner_id", "owners", "id")
            .AddForeignKey("fk_parts_thing", "parts", "thing_id", "things", "id")
            .CreateIndex("ix_things_qty", "things", "qty")
            .CreateUniqueIndex("uq_things_note", "things", "note")
            .InsertData("owners", ["id"], [1L])
            .InsertData("things", ["id", "owner_id", "qty", "note"], [1L, 1L, 5, "x"], [2L, 1L, 6, "y"])
            .InsertData("parts", ["id", "thing_id"], [1L, 1L]));
        // A trigger the host wrote by hand, and on SQLite a view: the rebuild puts both back.
        if (Postgres)
        {
            await ExecAsync("CREATE FUNCTION fn_things_log() RETURNS trigger AS $$ BEGIN INSERT INTO things_log (thing_id) VALUES (NEW.id); RETURN NEW; END $$ LANGUAGE plpgsql");
            await ExecAsync("CREATE TRIGGER trg_things_log AFTER INSERT ON things FOR EACH ROW EXECUTE FUNCTION fn_things_log()");
        }
        else
        {
            await ExecAsync("CREATE TRIGGER trg_things_log AFTER INSERT ON things BEGIN INSERT INTO things_log (thing_id) VALUES (NEW.id); END");
            await ExecAsync("CREATE VIEW v_things AS SELECT id, qty FROM things");
        }

        await AlterAsync("things", "qty", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64).SetDefault(9).SetNotNull());

        Assert.Equal([5L, 6L], (await ColumnAsync("SELECT qty FROM things ORDER BY id")).Select(Long));
        Assert.Equal(1L, await CountAsync(string.Format(CultureInfo.InvariantCulture, indexQuery, "ix_things_qty")));
        Assert.Equal(1L, await CountAsync(string.Format(CultureInfo.InvariantCulture, indexQuery, "uq_things_note")));
        await ExecAsync("INSERT INTO things (id, owner_id, note) VALUES (3, 1, 'z')");
        Assert.Equal(9L, Long(await ScalarAsync("SELECT qty FROM things WHERE id = 3")));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM things_log WHERE thing_id = 3"));
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO things (id, owner_id, note) VALUES (4, 1, 'z')")));
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO things (id, owner_id, qty, note) VALUES (5, 1, NULL, 'w')")));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM parts"));
        if (foreignKeyCheck is not null) Assert.Equal(0L, await CountAsync(foreignKeyCheck));
        if (!Postgres) Assert.Equal(3L, await CountAsync("SELECT count(*) FROM v_things"));
    }

    // AC4: a rule over rows that break it fails the unit and changes nothing.
    public async Task NotNullOverNullsAsync()
    {
        await RunAsync(b => b
            .CreateTable("holes", t => t.Column("id", ColumnType.Int64, false, true).Column("v", ColumnType.Int32))
            .InsertData("holes", ["id", "v"], [1L, 1], [2L, null], [3L, 3]));
        var version = "9" + (_version + 1).ToString("D3", CultureInfo.InvariantCulture) + "_alter";

        await RefusedAsync(b => b.AlterColumn("holes", "v", c => c.SetNotNull()));

        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'"));
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM holes"));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM holes WHERE v IS NULL"));
        await ExecAsync("INSERT INTO holes (id, v) VALUES (4, NULL)");
        Assert.Equal("integer", await TypeAsync("holes", "v"));
    }

    public async Task StaleFromAsync()
    {
        await RunAsync(b => b
            .CreateTable("stale", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("amount", 10, 2))
            .InsertData("stale", ["id", "amount"], [1L, 1.5m]));

        var refusal = await RefusedAsync(b => b.AlterColumn("stale", "amount", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64)));

        Assert.Contains("amount", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(1.5m, Decimal(await ScalarAsync("SELECT amount FROM stale")));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM stale"));
    }

    public async Task AddThenAlterInOneUnitAsync()
    {
        await RunAsync(b => b.CreateTable("grow", t => t.Column("id", ColumnType.Int64, false, true)).InsertData("grow", ["id"], [1L]));

        await RunAsync(b => b
            .AddColumn("grow", "extra", ColumnType.Int32)
            .AlterColumn("grow", "extra", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64).SetDefault(3)));

        await ExecAsync("INSERT INTO grow (id) VALUES (2)");
        Assert.Equal(3L, Long(await ScalarAsync("SELECT extra FROM grow WHERE id = 2")));
        Assert.Equal(Postgres ? "bigint" : "integer", await TypeAsync("grow", "extra"));
    }

    public async Task MissingByNameAsync()
    {
        await RunAsync(b => b.CreateTable("known", t => t.Column("id", ColumnType.Int64, false, true)));

        var column = await RefusedAsync(b => b.AlterColumn("known", "nope", c => c.SetNotNull()));
        var table = await RefusedAsync(b => b.AlterColumn("ghost", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64)));

        Assert.Contains("nope", column.Message, StringComparison.Ordinal);
        Assert.Contains("ghost", table.Message, StringComparison.Ordinal);
    }

    public async Task InvalidNodeIsRefusedBeforeAnyUnitAsync()
    {
        var bad = MigrationContribution.Of(
            "9900_bad", Reversibility.Irreversible,
            [new CreateTable("never", [new ColumnDef("id", new TypeRef(ColumnType.Int64), false)]),
             new AlterColumn("never", "id", new TypeRef(ColumnType.Int64), new TypeRef(ColumnType.Int32))]);

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [bad]));

        Assert.IsType<NotSupportedException>(refusal);
        Assert.NotNull(await Record.ExceptionAsync(() => CountAsync("SELECT count(*) FROM never")));
    }

    public async Task DecimalPrecisionAsync()
    {
        await RunAsync(b => b
            .CreateTable("amounts", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 10, 2))
            .InsertData("amounts", ["id", "v"], [1L, 12.34m], [2L, 123456.78m]));

        await RefusedAsync(b => b.AlterColumn("amounts", "v", c => c.ChangeType(new TypeRef(ColumnType.Decimal, 10, 2), new TypeRef(ColumnType.Decimal, 6, 2))));

        Assert.Equal(123456.78m, Decimal(await ScalarAsync("SELECT v FROM amounts WHERE id = 2")));
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM amounts"));
        await AlterAsync("amounts", "v", c => c.ChangeType(new TypeRef(ColumnType.Decimal, 10, 2), new TypeRef(ColumnType.Decimal, 8, 2)));
        Assert.Equal([12.34m, 123456.78m], (await ColumnAsync("SELECT v FROM amounts ORDER BY id")).Select(Decimal));
    }

    public async Task ViewsAsync()
    {
        await RunAsync(b => b
            .CreateTable("v1", t => t.Column("id", ColumnType.Int64, false, true).Column("n", ColumnType.Int32))
            .CreateTable("v2", t => t.Column("id", ColumnType.Int64, false, true).Column("n", ColumnType.Int32))
            .InsertData("v1", ["id", "n"], [1L, 1])
            .InsertData("v2", ["id", "n"], [1L, 1]));
        await ExecAsync("CREATE VIEW view_v1 AS SELECT id, n FROM v1");
        await ExecAsync("CREATE VIEW view_v2 AS SELECT id, n FROM v2");

        var direct = await Record.ExceptionAsync(() => AlterAsync("v1", "n", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64)));
        if (Postgres)
        {
            // PostgreSQL refuses a type change under a view; the engine says so, and nothing changes.
            Assert.NotNull(direct);
            Assert.Contains("view", direct.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("integer", await TypeAsync("v1", "n"));
        }
        else
        {
            Assert.Null(direct);
        }
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM view_v1"));

        // The way on PostgreSQL, and harmless on SQLite: drop the view, change the column, create the view again.
        await ExecAsync("DROP VIEW view_v2");
        await AlterAsync("v2", "n", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64));
        await ExecAsync("CREATE VIEW view_v2 AS SELECT id, n FROM v2");
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM view_v2"));
    }

    // ORML-421 on real SQLite: a type change that rewrites the stored type is refused while an index predicate, a generated
    // column or a view reads the column (they would be read again under the new type: a row would leave a partial unique
    // index and a duplicate would be accepted), nothing changes, and a change that plans nothing is not refused.
    public async Task ReadersAsync()
    {
        await RunAsync(b => b
            .CreateTable("rt", t => t.Column("id", ColumnType.Int64, false, true).Column("c", ColumnType.Int32).Column("z", ColumnType.Text))
            .InsertData("rt", ["id", "c", "z"], [1L, 10, "a"]));
        await ExecAsync("CREATE UNIQUE INDEX ux_rt ON rt (z) WHERE c > 5");

        var index = await RefusedAsync(b => b.AlterColumn("rt", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Text)));
        Assert.Contains("ux_rt", index.Message, StringComparison.Ordinal);
        Assert.Equal("integer", await TypeAsync("rt", "c"));
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO rt (id, c, z) VALUES (2, 10, 'a')")));

        await AlterAsync("rt", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64));
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO rt (id, c, z) VALUES (3, 10, 'a')")));
        await ExecAsync("DROP INDEX ux_rt");

        await ExecAsync("CREATE VIEW view_rt AS SELECT id, c FROM rt");
        var view = await RefusedAsync(b => b.AlterColumn("rt", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Text)));
        Assert.Contains("view_rt", view.Message, StringComparison.Ordinal);
        await ExecAsync("DROP VIEW view_rt");

        await ExecAsync("CREATE TABLE rg (id integer NOT NULL PRIMARY KEY, c integer, b integer GENERATED ALWAYS AS (c > 5) VIRTUAL)");
        await ExecAsync("INSERT INTO rg (id, c) VALUES (1, 10)");
        var generated = await RefusedAsync(b => b.AlterColumn("rg", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Text)));
        Assert.Contains("generated column 'b'", generated.Message, StringComparison.Ordinal);
        Assert.Equal(1L, Long(await ScalarAsync("SELECT b FROM rg WHERE id = 1")));

        await RunAsync(b => b
            .CreateTable("rp", t => t.Column("id", ColumnType.Int64, false, true).Column("c", ColumnType.Int32))
            .CreateIndex("ix_rp_c", "rp", "c"));
        await AlterAsync("rp", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Text));
        Assert.Equal("text", await TypeAsync("rp", "c"));
    }

    // ORML-421 / ORML-282 QA probe: a view that joins with NATURAL reads the changed column without spelling it.
    public async Task NaturalReadersAsync()
    {
        await RunAsync(b => b
            .CreateTable("nt", t => t.Column("id", ColumnType.Int64, false, true).Column("c", ColumnType.Int32))
            .CreateTable("nu", t => t.Column("c", ColumnType.Int32).Column("w", ColumnType.Text))
            .InsertData("nt", ["id", "c"], [1L, 10])
            .InsertData("nu", ["c", "w"], [10, "x"]));
        await ExecAsync("CREATE VIEW nv AS SELECT nt.id FROM nt NATURAL JOIN nu");
        Assert.Equal(1L, Long(await ScalarAsync("SELECT count(*) FROM nv")));

        var refusal = await RefusedAsync(b => b.AlterColumn("nt", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Text)));

        Assert.Contains("the view 'nv'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("integer", await TypeAsync("nt", "c"));
        Assert.Equal(1L, Long(await ScalarAsync("SELECT count(*) FROM nv")));

        await AlterAsync("nt", "c", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64));
        Assert.Equal(1L, Long(await ScalarAsync("SELECT count(*) FROM nv")));
    }

    // ORML-436 on real SQLite: SQLite reads a single-quoted string as a name where a name is expected, so a view that says
    // t.'a' reads the column; the type change is refused by name, and the table, its rows and the view stay as they were.
    public async Task QuotedNameReadersAsync()
    {
        await RunAsync(b => b
            .CreateTable("qt", t => t.Column("id", ColumnType.Int64, false, true).Column("a", ColumnType.Int32))
            .InsertData("qt", ["id", "a"], [1L, 10], [2L, 2]));
        await ExecAsync("CREATE VIEW qv AS SELECT id FROM qt WHERE qt.'a' > 3");
        Assert.Equal([1L], (await ColumnAsync("SELECT id FROM qv")).Select(Long));

        var refusal = await RefusedAsync(b => b.AlterColumn("qt", "a", c => c.ChangeType(ColumnType.Int32, ColumnType.Text)));

        Assert.Contains("the view 'qv'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("integer", await TypeAsync("qt", "a"));
        Assert.Equal([10L, 2L], (await ColumnAsync("SELECT a FROM qt ORDER BY id")).Select(Long));
        Assert.Equal([1L], (await ColumnAsync("SELECT id FROM qv")).Select(Long));

        await AlterAsync("qt", "a", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64));
        Assert.Equal([1L], (await ColumnAsync("SELECT id FROM qv")).Select(Long));
    }

    // ORML-437 on real SQLite: a table may hold the columns "é" and "É" (SQLite folds the case of ASCII letters only); the
    // column a call names is the column that is changed, and a drop of one leaves the other.
    public async Task NonAsciiCaseAsync()
    {
        await ExecAsync("CREATE TABLE ns (id INTEGER PRIMARY KEY, \"é\" INTEGER, \"É\" INTEGER)");
        await ExecAsync("INSERT INTO ns VALUES (1, 10, 20)");

        await AlterAsync("ns", "É", c => c.SetNotNull().SetDefault(7));

        var stored = (string)(await ScalarAsync("SELECT sql FROM sqlite_master WHERE name = 'ns'"))!;
        Assert.Contains("\"é\" INTEGER,", stored, StringComparison.Ordinal);
        Assert.Contains("\"É\" INTEGER NOT NULL DEFAULT 7", stored, StringComparison.Ordinal);

        await AlterAsync("ns", "É", c => c.ChangeType(ColumnType.Int32, ColumnType.Text));

        Assert.Equal("integer", await TypeAsync("ns", "é"));
        Assert.Equal("text", await TypeAsync("ns", "É"));
        Assert.Equal(10L, Long(await ScalarAsync("SELECT \"é\" FROM ns")));

        await RunAsync(b => b.DropColumn("ns", "É"));

        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM pragma_table_info('ns') WHERE name = 'é'"));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pragma_table_info('ns') WHERE name = 'É'"));
        Assert.Equal(10L, Long(await ScalarAsync("SELECT \"é\" FROM ns")));
    }

    // AC5: no derived inverse; a declared Down reverts, a migration without one is refused by the existing derivation.
    public async Task DownAsync()
    {
        await RunAsync(b => b.CreateTable("downs", t => t.Column("id", ColumnType.Int64, false, true).Column("label", ColumnType.Text)));
        var declared = Contribution(
            b => b.AlterColumn("downs", "label", c => c.SetDefault("up")),
            b => b.AlterColumn("downs", "label", c => c.DropDefault()));
        var undeclared = MigrationContribution.Of(
            "9990_no_down", Reversibility.Reversible, [new AlterColumn("downs", "label", Nullable: false)]);

        await MigrationRunner.RunAsync(source, provider, [declared]);
        await ExecAsync("INSERT INTO downs (id) VALUES (1)");
        Assert.Equal("up", await ScalarAsync("SELECT label FROM downs WHERE id = 1"));

        await MigrationRunner.RevertAsync(source, provider, declared);
        await ExecAsync("INSERT INTO downs (id) VALUES (2)");
        Assert.True(await ScalarAsync("SELECT label FROM downs WHERE id = 2") is null or DBNull);

        Assert.NotNull(await Record.ExceptionAsync(() => MigrationRunner.RevertAsync(source, provider, undeclared)));
    }

    // ---- reading the database

    private static long Long(object? value) => Convert.ToInt64(value, CultureInfo.InvariantCulture);

    private static decimal Decimal(object? value) => Convert.ToDecimal(value, CultureInfo.InvariantCulture);

    private async Task<string> TypeAsync(string table, string column) =>
        ((string?)await ScalarAsync(string.Format(CultureInfo.InvariantCulture, typeQuery, table, column)) ?? "").ToLowerInvariant();

    private async Task<long> CountAsync(string sql) => Long(await ScalarAsync(sql));

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = source.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private async Task<List<object?>> ColumnAsync(string sql)
    {
        await using var connection = source.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<object?>();
        while (await reader.ReadAsync()) values.Add(reader.GetValue(0));
        return values;
    }

    private async Task ExecAsync(string sql)
    {
        await using var connection = source.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
