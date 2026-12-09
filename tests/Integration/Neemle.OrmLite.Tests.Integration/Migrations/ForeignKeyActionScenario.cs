using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-278 on a real engine: the foreign keys a host writes with the builder's new AddForeignKey members, run by the
// migration runner, then read back through the provider's own schema catalog and enforced by the engine itself. The two
// engine classes pass in only what differs between them: how to connect, what turns enforcement on for a connection,
// and what the engine's refusal of a row with no parent looks like.
internal sealed class ForeignKeyActionScenario(
    DbDataSource source,
    ISqlProvider provider,
    Func<DbConnection> open,
    string? enforce,
    Func<Exception, bool> isForeignKeyViolation)
{
    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("parent", t => t.Column("id", ColumnType.Int64, false, true))
            .CreateTable("pair", t => t.Column("a", ColumnType.Int64, false).Column("b", ColumnType.Int64, false))
            .CreateUniqueIndex("uq_pair_ab", "pair", "a", "b")
            .CreateTable("c_cascade", t => t.Column("id", ColumnType.Int64, false, true).Column("parent_id", ColumnType.Int64, false))
            .CreateTable("c_setnull", t => t.Column("id", ColumnType.Int64, false, true).Column("parent_id", ColumnType.Int64))
            .CreateTable("c_pair", t => t
                .Column("id", ColumnType.Int64, false, true).Column("x", ColumnType.Int64).Column("y", ColumnType.Int64))
            .CreateTable("c_actions", t =>
            {
                t.Column("id", ColumnType.Int64, false, true);
                for (var i = 1; i <= 10; i++) t.Column("k" + i, ColumnType.Int64);
            });
    }

    // One key per member: the single-column one with an action, the list one with two columns.
    private sealed class Keys : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .AddForeignKeyWithActions("fk_cascade", "c_cascade", "parent_id", "parent", "id", ReferentialAction.Cascade)
            .AddForeignKeyWithActions("fk_setnull", "c_setnull", "parent_id", "parent", "id", ReferentialAction.SetNull)
            .AddCompositeForeignKey("fk_pair", "c_pair", ["x", "y"], "pair", ["a", "b"], ReferentialAction.Cascade);
    }

    // Ten distinct child columns, one per key, so that SQLite, which names a key by its parent and
    // columns, reads each one back by its own name.
    private sealed class Actions : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .AddForeignKeyWithActions("fk_d_no_action", "c_actions", "k1", "parent", "id", ReferentialAction.NoAction)
            .AddForeignKeyWithActions("fk_d_restrict", "c_actions", "k2", "parent", "id", ReferentialAction.Restrict)
            .AddForeignKeyWithActions("fk_d_cascade", "c_actions", "k3", "parent", "id", ReferentialAction.Cascade)
            .AddForeignKeyWithActions("fk_d_set_null", "c_actions", "k4", "parent", "id", ReferentialAction.SetNull)
            .AddForeignKeyWithActions(
                "fk_u_no_action", "c_actions", "k5", "parent", "id", null, ReferentialAction.NoAction)
            .AddForeignKeyWithActions(
                "fk_u_restrict", "c_actions", "k6", "parent", "id", onUpdate: ReferentialAction.Restrict)
            .AddCompositeForeignKey(
                "fk_u_cascade", "c_actions", ["k7"], "parent", ["id"], null, ReferentialAction.Cascade)
            .AddForeignKeyWithActions(
                "fk_u_set_null", "c_actions", "k8", "parent", "id", null, ReferentialAction.SetNull)
            .AddForeignKeyWithActions("fk_both", "c_actions", "k9", "parent", "id", ReferentialAction.SetNull, ReferentialAction.Cascade)
            .AddForeignKey("fk_plain", "c_actions", "k10", "parent", "id");
    }

    // A later migration that changes the tables the keys sit on: SQLite rebuilds both, PostgreSQL alters them.
    private sealed class Later : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .AddColumn("c_pair", "seen_at", ColumnType.Timestamp, false, Defaults.Now)
            .AddColumn("c_cascade", "seen_at", ColumnType.Timestamp, false, Defaults.Now);
    }

    private static readonly MigrationContribution TablesRun =
        MigrationContribution.For<Tables>("0001_tables", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution KeysRun =
        MigrationContribution.For<Keys>("0002_keys", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution ActionsRun =
        MigrationContribution.For<Actions>("0003_actions", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution LaterRun =
        MigrationContribution.For<Later>("0004_later", Reversibility.Reversible, overridesDown: false);

    private static MigrationContribution Declaring(string version, Action<MigrationBuilder> up) =>
        MigrationContribution.Of(version, Reversibility.Reversible, []) with
        {
            Nodes = target =>
            {
                var builder = new MigrationBuilder(target);
                up(builder);
                return builder.Nodes;
            },
        };

    private static readonly string[] One = ["id"];

    // Each of these is refused where the migration is written, so its unit never begins: no history row, no table.
    private static readonly (string Version, Action<MigrationBuilder> Up, Type Type, string Parameter)[] Refused =
    [
        ("0090_null_columns", b => b.CreateTable("marker", t => t.Column("x", ColumnType.Int64))
            .AddCompositeForeignKey("fk_r", "marker", (IReadOnlyList<string>)null!, "parent", One), typeof(ArgumentNullException), "columns"),
        ("0091_null_referenced", b => b.CreateTable("marker", t => t.Column("x", ColumnType.Int64))
            .AddCompositeForeignKey("fk_r", "marker", ["x"], "parent", (IReadOnlyList<string>)null!), typeof(ArgumentNullException), "refColumns"),
        ("0092_empty", b => b.CreateTable("marker", t => t.Column("x", ColumnType.Int64))
            .AddCompositeForeignKey("fk_r", "marker", [], "parent", []), typeof(ArgumentException), "columns"),
        ("0093_mismatch", b => b.CreateTable("marker", t => t.Column("x", ColumnType.Int64))
            .AddCompositeForeignKey(
                "fk_r", "marker", ["x", "y"], "parent", One), typeof(ArgumentException), "refColumns"),
        ("0094_undefined_delete", b => b.CreateTable("marker", t => t.Column("x", ColumnType.Int64))
            .AddForeignKeyWithActions("fk_r", "marker", "x", "parent", "id", (ReferentialAction)99), typeof(ArgumentOutOfRangeException), "onDelete"),
        ("0095_undefined_update", b => b.CreateTable("marker", t => t.Column("x", ColumnType.Int64))
            .AddCompositeForeignKey("fk_r", "marker", ["x"], "parent", One, null, (ReferentialAction)99), typeof(ArgumentOutOfRangeException), "onUpdate"),
    ];

    public async Task RunAsync()
    {
        await MigrationRunner.RunAsync(source, provider, [TablesRun, KeysRun, ActionsRun]);

        await AssertCascadeAsync();
        await AssertSetNullAsync();
        await AssertEveryActionReadBackAsync();
        await AssertTwoColumnKeyAsync();

        await MigrationRunner.RunAsync(source, provider, [TablesRun, KeysRun, ActionsRun, LaterRun]);

        await AssertKeysSurviveLaterChangeAsync();
        await AssertRefusalsLeaveNothingAsync();

        await MigrationRunner.RevertAsync(source, provider, ActionsRun);
        await MigrationRunner.RevertAsync(source, provider, KeysRun);

        await AssertKeysDroppedAsync();
    }

    // I1: ON DELETE CASCADE: deleting the parent deletes its children.
    private async Task AssertCascadeAsync()
    {
        var key = Assert.Single(await KeysAsync("c_cascade"));
        AssertKey(key, "fk_cascade", ["parent_id"], "parent", ["id"], ReferentialAction.Cascade, ReferentialAction.NoAction);
        await ExecAsync("INSERT INTO parent (id) VALUES (1)");
        await ExecAsync("INSERT INTO c_cascade (id, parent_id) VALUES (1, 1), (2, 1)");
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM c_cascade"));

        await ExecAsync("DELETE FROM parent WHERE id = 1");

        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM c_cascade"));
    }

    // I2: ON DELETE SET NULL on a nullable column: the children stay and lose their parent.
    private async Task AssertSetNullAsync()
    {
        var key = Assert.Single(await KeysAsync("c_setnull"));
        AssertKey(key, "fk_setnull", ["parent_id"], "parent", ["id"], ReferentialAction.SetNull, ReferentialAction.NoAction);
        await ExecAsync("INSERT INTO parent (id) VALUES (2)");
        await ExecAsync("INSERT INTO c_setnull (id, parent_id) VALUES (1, 2), (2, 2)");

        await ExecAsync("DELETE FROM parent WHERE id = 2");

        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM c_setnull"));
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM c_setnull WHERE parent_id IS NULL"));
    }

    // I3: every action in both positions is what the catalog reads back, and the five-string member leaves the defaults.
    // ON UPDATE is proved by this read-back alone.
    private async Task AssertEveryActionReadBackAsync()
    {
        var keys = (await KeysAsync("c_actions")).ToDictionary(k => k.Name!, StringComparer.Ordinal);

        Assert.Equal(10, keys.Count);
        var (no, restrict, cascade, setNull) = (ReferentialAction.NoAction, ReferentialAction.Restrict, ReferentialAction.Cascade, ReferentialAction.SetNull);
        AssertKey(keys["fk_d_no_action"], "fk_d_no_action", ["k1"], "parent", ["id"], no, no);
        AssertKey(keys["fk_d_restrict"], "fk_d_restrict", ["k2"], "parent", ["id"], restrict, no);
        AssertKey(keys["fk_d_cascade"], "fk_d_cascade", ["k3"], "parent", ["id"], cascade, no);
        AssertKey(keys["fk_d_set_null"], "fk_d_set_null", ["k4"], "parent", ["id"], setNull, no);
        AssertKey(keys["fk_u_no_action"], "fk_u_no_action", ["k5"], "parent", ["id"], no, no);
        AssertKey(keys["fk_u_restrict"], "fk_u_restrict", ["k6"], "parent", ["id"], no, restrict);
        AssertKey(keys["fk_u_cascade"], "fk_u_cascade", ["k7"], "parent", ["id"], no, cascade);
        AssertKey(keys["fk_u_set_null"], "fk_u_set_null", ["k8"], "parent", ["id"], no, setNull);
        AssertKey(keys["fk_both"], "fk_both", ["k9"], "parent", ["id"], setNull, cascade);
        AssertKey(keys["fk_plain"], "fk_plain", ["k10"], "parent", ["id"], no, no);
    }

    // I4: a key over two columns reads back in its order, refuses a row that matches half of it, accepts a full match,
    // and cascades over both columns.
    private async Task AssertTwoColumnKeyAsync()
    {
        var key = Assert.Single(await KeysAsync("c_pair"));
        AssertKey(key, "fk_pair", ["x", "y"], "pair", ["a", "b"], ReferentialAction.Cascade, ReferentialAction.NoAction);
        await ExecAsync("INSERT INTO pair (a, b) VALUES (1, 10), (1, 11), (2, 20)");

        // (1, 20) is half of (1, 10) and half of (2, 20) and the whole of neither.
        var refusal = await Record.ExceptionAsync(() => ExecAsync("INSERT INTO c_pair (id, x, y) VALUES (9, 1, 20)"));
        Assert.True(refusal is not null && isForeignKeyViolation(refusal), "the engine did not refuse the half match: " + refusal);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM c_pair"));

        await ExecAsync("INSERT INTO c_pair (id, x, y) VALUES (1, 1, 10), (2, 1, 11), (3, 2, 20)");
        await ExecAsync("DELETE FROM pair WHERE a = 1 AND b = 10");

        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM c_pair"));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM c_pair WHERE x = 1 AND y = 10"));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM c_pair WHERE x = 1 AND y = 11"));
    }

    // I6: a later change to the tables keeps the keys, their actions and the rows.
    private async Task AssertKeysSurviveLaterChangeAsync()
    {
        var pair = Assert.Single(await KeysAsync("c_pair"));
        AssertKey(pair, "fk_pair", ["x", "y"], "pair", ["a", "b"], ReferentialAction.Cascade, ReferentialAction.NoAction);
        var cascade = Assert.Single(await KeysAsync("c_cascade"));
        AssertKey(cascade, "fk_cascade", ["parent_id"], "parent", ["id"], ReferentialAction.Cascade, ReferentialAction.NoAction);
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM c_pair"));
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM c_pair WHERE seen_at IS NOT NULL"));
        Assert.Equal(10, (await KeysAsync("c_actions")).Count);

        var refusal = await Record.ExceptionAsync(() => ExecAsync("INSERT INTO c_pair (id, x, y) VALUES (9, 2, 10)"));
        Assert.True(refusal is not null && isForeignKeyViolation(refusal), "the key no longer holds: " + refusal);
    }

    // I7: a refusal at the builder fails the run before the migration's unit begins.
    private async Task AssertRefusalsLeaveNothingAsync()
    {
        foreach (var (version, up, type, parameter) in Refused)
        {
            var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(
                source, provider, [TablesRun, KeysRun, ActionsRun, LaterRun, Declaring(version, up)]));

            Assert.True(refusal?.GetType() == type, version + ": " + refusal);
            Assert.Equal(parameter, ((ArgumentException)refusal!).ParamName);
            Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'"));
            Assert.False(await TableExistsAsync("marker"), version + " left its table behind");
        }
    }

    // I5: the Down derived for a migration holding the keys is a drop of each of them.
    private async Task AssertKeysDroppedAsync()
    {
        foreach (var table in new[] { "c_cascade", "c_setnull", "c_pair", "c_actions" })
            Assert.Empty(await KeysAsync(table));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version IN ('0002_keys', '0003_actions')"));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '0004_later'"));

        // With the keys gone a row with no parent is accepted, which it was not while the key held.
        await ExecAsync("INSERT INTO c_pair (id, x, y) VALUES (9, 7, 7)");
    }

    private static void AssertKey(
        CatalogForeignKey key, string name, string[] columns, string table, string[] referenced,
        ReferentialAction onDelete, ReferentialAction onUpdate)
    {
        Assert.Equal(name, key.Name);
        Assert.Equal(columns, key.Columns);
        Assert.Equal(table, key.ReferencedTable);
        Assert.Equal(referenced, key.ReferencedColumns);
        Assert.Equal(onDelete, key.OnDelete);
        Assert.Equal(onUpdate, key.OnUpdate);
    }

    private async Task<IReadOnlyList<CatalogForeignKey>> KeysAsync(string table)
    {
        await using var connection = open();
        await connection.OpenAsync();
        return await provider.CreateCatalog(connection).ForeignKeysAsync(table);
    }

    private async Task<bool> TableExistsAsync(string table)
    {
        await using var connection = open();
        await connection.OpenAsync();
        return await provider.CreateCatalog(connection).TableExistsAsync(table);
    }

    private async Task ExecAsync(string sql)
    {
        await using var connection = await OpenEnforcedAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = await OpenEnforcedAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task<DbConnection> OpenEnforcedAsync()
    {
        var connection = open();
        await connection.OpenAsync();
        if (enforce is null) return connection;
        await using var command = connection.CreateCommand();
        command.CommandText = enforce;
        await command.ExecuteNonQueryAsync();
        return connection;
    }
}
