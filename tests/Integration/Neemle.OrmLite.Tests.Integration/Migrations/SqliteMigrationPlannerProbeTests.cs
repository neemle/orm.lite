// THROWAWAY PROBE (ORML-341 slice 2), never merged. Each test states the behaviour that would be correct; a failure on a
// real SQLite confirms the candidate defect that the TL plan named by reading.
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteMigrationPlannerProbeTests
{
    private static (DbDataSource Source, ISqlProvider Provider) Open(SqliteFiles files)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("probe.db") };
        return (
            SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options));
    }

    private static async Task SqlAsync(DbDataSource source, params string[] statements)
    {
        await using var connection = await source.OpenConnectionAsync();
        foreach (var statement in statements) await SqliteFiles.ExecAsync(connection, statement);
    }

    private static async Task<long> CountAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        return Convert.ToInt64(await SqliteFiles.ScalarAsync(connection, sql));
    }

    private static NodeList Cols(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    private static ReconcileIndex Live(string index, string table, string[] columns) => new(
        new CreateIndex(index, table, Cols(columns), true, new Where([new IsNull(new ColumnRef("deleted_at"))])),
        Cols([.. columns, "deleted_at"]),
        Cols(columns));

    [Fact]
    public async Task L1_a_reconcile_leaves_the_same_named_index_of_another_table()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(
            source,
            "CREATE TABLE a (code TEXT)",
            "CREATE TABLE b (code TEXT)",
            "CREATE UNIQUE INDEX ix_code ON b (code)");

        var thrown = await Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(
            source, provider, [new ReconcileIndex(new CreateIndex("ix_code", "a", Cols("code")), Cols("code"))]));

        var kept = await CountAsync(
            source, "SELECT count(*) FROM sqlite_schema WHERE type = 'index' AND name = 'ix_code' AND tbl_name = 'b'");
        Assert.True(kept == 1, $"table b lost its unique index ix_code; the migration threw: {thrown?.Message ?? "nothing"}");
    }

    private static async Task<long> MarkerCountAsync(DbDataSource source, string key) =>
        await CountAsync(source, $"SELECT count(*) FROM orm_object_markers WHERE object_key = '{key}'");

    [Fact]
    public async Task L4_a_column_drop_leaves_the_soft_delete_marker_of_another_table()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(
            source,
            "CREATE TABLE \"a.b\" (id INTEGER PRIMARY KEY)",
            "CREATE TABLE a (id INTEGER PRIMARY KEY, \"b.deleted_at\" TEXT)");
        await MigrationRunner.ApplyAsync(source, provider, [new SoftDeleteColumn("a.b", "0100", false)]);
        Assert.Equal(1L, await MarkerCountAsync(source, "column:a.b.deleted_at"));

        var thrown = await Record.ExceptionAsync(
            () => MigrationRunner.ApplyAsync(source, provider, [new DropColumn("a", "b.deleted_at")]));

        var marker = await MarkerCountAsync(source, "column:a.b.deleted_at");
        await MigrationRunner.ApplyAsync(source, provider, [new SoftDeleteColumn("a.b", "0100", true)]);
        var column = await CountAsync(source, "SELECT count(*) FROM pragma_table_info('a.b') WHERE name = 'deleted_at'");
        Assert.True(
            marker == 1 && column == 0,
            $"marker rows of a.b after the drop on a: {marker}; deleted_at columns of a.b after its removal: {column}; "
            + $"the drop threw: {thrown?.Message ?? "nothing"}");
    }

    [Fact]
    public async Task L4_a_table_drop_leaves_the_marker_of_another_table()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(source, "CREATE TABLE a (id INTEGER PRIMARY KEY)", "CREATE TABLE \"a.b\" (id INTEGER PRIMARY KEY)");
        await SqlAsync(
            source,
            "CREATE TABLE orm_object_markers (object_key text NOT NULL PRIMARY KEY, marker text NOT NULL)",
            "ALTER TABLE a ADD COLUMN \"b.deleted_at\" TEXT",
            "INSERT INTO orm_object_markers VALUES ('column:a.b.deleted_at', '0100')");

        var thrown = await Record.ExceptionAsync(
            () => MigrationRunner.ApplyAsync(source, provider, [new DropTable("a.b")]));

        var marker = await MarkerCountAsync(source, "column:a.b.deleted_at");
        Assert.True(marker == 1, $"the marker of column b.deleted_at of table a is gone; the drop threw: {thrown?.Message ?? "nothing"}");
    }

    [Fact]
    public async Task L5_a_unique_index_over_a_twin_column_does_not_collide()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(
            source,
            "CREATE TABLE t (\"é\" TEXT, \"É\" TEXT, deleted_at TEXT)",
            "CREATE UNIQUE INDEX ux_upper ON t (\"É\")");

        var thrown = await Record.ExceptionAsync(
            () => MigrationRunner.ApplyAsync(source, provider, [Live("ix_live", "t", ["é"])]));

        Assert.Null(thrown);
    }

    [Fact]
    public async Task L5_lower_on_the_text_twin_of_a_decimal_column_is_indexed()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("t", NodeList.Of(
        [
            new ColumnDef("É", new TypeRef(ColumnType.Decimal, 10, 2)),
            new ColumnDef("é", new TypeRef(ColumnType.Text)),
        ]))]);

        var thrown = await Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(
            source, provider, [new CreateIndex("ix", "t", [new Call(Fn.Lower, [new ColumnRef("é")])])]));

        Assert.Null(thrown);
    }

    [Fact]
    public async Task L5_a_sequence_table_with_a_long_s_column_is_not_the_library_table()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(
            source,
            "CREATE TABLE orm_sequences (name text, \"\u017Ftart\" integer, increment integer, last integer, created_by text)");

        var thrown = await Record.ExceptionAsync(
            () => MigrationRunner.ApplyAsync(source, provider, [new DropSequence("s")]));

        Assert.IsType<InvalidOperationException>(thrown);
    }

    [Fact]
    public async Task L7_a_unique_index_with_a_repeated_member_is_no_twin_of_two_columns()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(
            source,
            "CREATE TABLE t (a TEXT, b TEXT, deleted_at TEXT)",
            "CREATE UNIQUE INDEX ux_aa ON t (a, a)");

        var thrown = await Record.ExceptionAsync(
            () => MigrationRunner.ApplyAsync(source, provider, [Live("ix_live", "t", ["a", "b"])]));

        Assert.Null(thrown);
    }

    [Fact]
    public async Task L7_control_a_unique_index_over_one_of_two_columns_is_no_twin()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(source, "CREATE TABLE t (a TEXT, b TEXT, deleted_at TEXT)", "CREATE UNIQUE INDEX ux_a ON t (a)");

        await MigrationRunner.ApplyAsync(source, provider, [Live("ix_live", "t", ["a", "b"])]);
    }

    [Fact]
    public async Task L9_a_soft_column_removal_plans_one_marker_delete()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SqlAsync(source, "CREATE TABLE t (id INTEGER PRIMARY KEY)");
        await MigrationRunner.ApplyAsync(source, provider, [new SoftDeleteColumn("t", "0100", false)]);
        var removal = new SoftDeleteColumn("t", "0100", true);
        await using var connection = await source.OpenConnectionAsync();
        await using var unit = await provider.Planner!.BeginUnitAsync(connection, [removal], CancellationToken.None);
        await using var transaction = await connection.BeginTransactionAsync();

        var plan = await unit.PlanAsync(removal, transaction, CancellationToken.None);

        Assert.Single(plan, s => s.Text.StartsWith("DELETE FROM", StringComparison.Ordinal));
    }

    [Fact]
    public async Task L2_a_failed_restore_of_enforcement_is_surfaced_or_retried()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var real = (SqliteConnection)await source.OpenConnectionAsync();
        var wrapper = new RefusingRestore(real);
        var unit = await provider.Planner!.BeginUnitAsync(wrapper, [new DropConstraint("t", "uq")], CancellationToken.None);

        var first = await Record.ExceptionAsync(async () => await unit.DisposeAsync());
        var second = await Record.ExceptionAsync(async () => await unit.DisposeAsync());

        var enforced = Convert.ToInt64(await SqliteFiles.ScalarAsync(real, "PRAGMA foreign_keys"));
        Assert.True(
            first is not null || second is not null || enforced == 1,
            $"enforcement is {enforced}, restore attempts {wrapper.Restores}, and neither disposal said so");
    }

    private sealed class RefusingRestore(SqliteConnection inner) : DbConnection
    {
        public int Restores { get; private set; }

        [AllowNull]
        public override string ConnectionString
        {
            get => inner.ConnectionString;
            set => inner.ConnectionString = value;
        }

        public override string Database => inner.Database;

        public override string DataSource => inner.DataSource;

        public override string ServerVersion => inner.ServerVersion;

        public override ConnectionState State => inner.State;

        public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);

        public override void Close() => inner.Close();

        public override void Open() => inner.Open();

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            inner.BeginTransaction(isolationLevel);

        protected override DbCommand CreateDbCommand() => new Forwarding(this, inner.CreateCommand());

        private sealed class Forwarding(RefusingRestore owner, SqliteCommand command) : DbCommand
        {
            [AllowNull]
            public override string CommandText
            {
                get => command.CommandText;
                set => command.CommandText = value;
            }

            public override int CommandTimeout
            {
                get => command.CommandTimeout;
                set => command.CommandTimeout = value;
            }

            public override CommandType CommandType { get; set; } = CommandType.Text;

            public override bool DesignTimeVisible { get; set; }

            public override UpdateRowSource UpdatedRowSource { get; set; }

            protected override DbConnection? DbConnection { get; set; } = owner;

            protected override DbParameterCollection DbParameterCollection => command.Parameters;

            protected override DbTransaction? DbTransaction { get; set; }

            public override void Cancel() => command.Cancel();

            public override void Prepare() => command.Prepare();

            protected override DbParameter CreateDbParameter() => command.CreateParameter();

            public override object? ExecuteScalar() => command.ExecuteScalar();

            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => command.ExecuteReader(behavior);

            public override int ExecuteNonQuery()
            {
                if (!command.CommandText.EndsWith("foreign_keys = ON", StringComparison.Ordinal))
                    return command.ExecuteNonQuery();
                owner.Restores++;
                throw new SqliteException("the restore is refused by the probe", 1);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) command.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
