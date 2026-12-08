using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Npgsql;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-120 and schema diff on a real engine (QA round 2, F15/F16): a generated-key table built by the migration baseline
/// re-diffs to NoOp, and one that schema diff creates is the same identity table the baseline would have built.
/// Each test migrates its own schema token on a database of its own, created by the test and never migrated with the
/// process-wide registry: the recipe that a schema diff emits lists the applied migration history of its database, and
/// it has a size limit, so a database that holds the baseline of every fixture the process happened to load before it
/// would make the test depend on how many that were (ORML-519). On SQLite that database is a file of its own, on
/// PostgreSQL a database of its own beside the engine's.
/// </summary>
public abstract class GeneratedKeySchemaDiffTests<TEngine>(TEngine engine)
    : EngineTests<TEngine>(engine), IAsyncLifetime where TEngine : Engine
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-it-sd-").FullName;

    private string DatabaseFile => Path.Combine(_folder, "sd.db");

    private string? _database;

    private string? _connection;

    private OrmContext? _own;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_own is not null) await _own.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
        if (_database is null) return;
        NpgsqlConnection.ClearAllPools();
        await using var admin = Engine.Raw();
        await admin.OpenAsync();
        await using var cmd = admin.CreateCommand();
        cmd.CommandText = "DROP DATABASE IF EXISTS \"" + _database + "\" WITH (FORCE)";
        await cmd.ExecuteNonQueryAsync();
    }

    private bool Sqlite => Engine.Name == "sqlite";

    private string Namespace => Sqlite ? "main" : "public";

    private async Task<OrmContext> ContextAsync()
    {
        if (_own is not null) return _own;
        if (Sqlite) return _own = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = DatabaseFile });
        Skip.IfNot(PostgresEngine.Available, PostgresEngine.PostgresVariable + " is not set");
        _database = "ormlite_it_sd_" + Guid.NewGuid().ToString("N");
        await using (var admin = Engine.Raw())
        {
            await admin.OpenAsync();
            _connection = new NpgsqlConnectionStringBuilder(admin.ConnectionString) { Database = _database }.ConnectionString;
            await using var create = admin.CreateCommand();
            create.CommandText = "CREATE DATABASE \"" + _database + "\"";
            await create.ExecuteNonQueryAsync();
        }
        return _own = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = _connection });
    }

    private async Task<string?> TextAsync(string sql)
    {
        await ContextAsync();
        await using DbConnection conn = Sqlite
            ? new SqliteConnection("Data Source=" + DatabaseFile + ";Pooling=False")
            : new NpgsqlConnection(_connection);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }

    private static EntityDescriptor Plain(string table) => EntityDescriptor.Of("Plain" + table, table, true)
        .Property("Id", "id", ColumnType.Text, false, true)
        .Property("Note", "note", ColumnType.Text, true, false);

    private static EntityDescriptor Generated(string table, ColumnType key) =>
        EntityDescriptor.Of("Generated" + table, table, true)
            .Property("Id", "id", key, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .GeneratedKey();

    private SchemaDiffTarget Target(OrmSchema schema, params string[] tables) =>
        new(schema, "it-v1", new("it-schema-diff", Namespace, tables), new(8, 40, 400, 20, 500));

    private async Task<SchemaDiffReport> CompareAsync(SchemaDiffTarget target) =>
        Diff.Compare(target, await Diff.ObserveAsync(await ContextAsync(), target));

    private static string Show(SchemaDiffReport report) => report.Status + " [" + string.Join("; ",
        report.Changes.Select(c => c.Kind + ":" + c.Object.Table + "." + c.Object.Column + ":" + c.Category)) + "]";

    private Task<string?> IdentityAsync(string table) => Sqlite
        ? TextAsync("SELECT sql FROM sqlite_master WHERE name = '" + table + "'")
        : TextAsync("SELECT is_identity FROM information_schema.columns WHERE table_name = '" + table + "' AND column_name = 'id'");

    [SkippableTheory(DisplayName = "AC-120-01 a generated-key table the migration baseline built re-diffs to NoOp")]
    [InlineData(ColumnType.Int64)]
    [InlineData(ColumnType.Int32)]
    public async Task A_baseline_generated_key_table_re_diffs_to_no_op(ColumnType key)
    {
        var table = "it_sd_base_" + key.ToString().ToLowerInvariant();
        var schema = OrmSchema.Of(table, Generated(table, key));
        await (await ContextAsync()).MigrateAsync(schema.Contributions());

        var report = await CompareAsync(Target(schema, table));

        Assert.True(report.Status == SchemaDiffStatus.NoOp, Show(report));
    }

    [SkippableFact(DisplayName = "AC-120-01 a plain key compared against a generated key reports the missing identity, not NoOp")]
    public async Task A_plain_key_is_not_an_identity()
    {
        var table = "it_sd_not_identity";
        var plain = EntityDescriptor.Of("NotIdentity", table, true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Name", "name", ColumnType.Text, false, false);
        await (await ContextAsync()).MigrateAsync(OrmSchema.Of(table, plain).Contributions());

        var report = await CompareAsync(Target(OrmSchema.Of(table, Generated(table, ColumnType.Int64)), table));

        Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
        Assert.Contains(report.Changes, c => c.Object.Column == "id" && c.Category == "identity");
    }

    [SkippableTheory(DisplayName = "AC-120-01 schema diff creates a new generated-key table with the baseline's identity beside a plain one, and both then re-diff to NoOp")]
    [InlineData(ColumnType.Int64)]
    [InlineData(ColumnType.Int32)]
    public async Task Schema_diff_creates_the_identity_table(ColumnType key)
    {
        var suffix = key.ToString().ToLowerInvariant();
        var existing = "it_sd_existing_" + suffix;
        var plain = "it_sd_plain_" + suffix;
        var table = "it_sd_new_" + suffix;
        var token = "it_sd_" + suffix;
        var context = await ContextAsync();
        var after = OrmSchema.Of(token, Plain(existing), Plain(plain), Generated(table, key));
        await context.MigrateAsync(OrmSchema.Of(token, Plain(existing)).Contributions());
        var report = await CompareAsync(Target(after, existing, plain, table));
        if (Sqlite && key == ColumnType.Int32)
        {
            // SQLite holds an int identity to the int range with a CHECK, which schema diff does not create: refused.
            Assert.Contains(report.Changes, c => c.Object.Table == table && c.Category == "unsupported-create-effects");
            Assert.NotEqual(SchemaDiffStatus.Changes, report.Status);
            return;
        }
        Assert.True(report.Status == SchemaDiffStatus.Changes, Show(report));

        var artifact = Diff.Emit(report, new("0099_it_generated_" + suffix, "It.Generated", "Recipe"));
        var applied = await SchemaDiffFixtureRunner.RunAsync(context, new SchemaDiffFixtureRequest(artifact,
            SchemaDiffFixtureMode.UpgradeObserved, new(artifact.ReviewDigest, "it-schema-diff"), new(after, [])));
        await TextAsync("INSERT INTO " + table + " (name) VALUES ('produced')");

        Assert.Equal(SchemaDiffApplyOutcome.Applied, applied.Outcome);
        Assert.Contains("with { Generated = true }", artifact.CSharpSource, StringComparison.Ordinal);
        Assert.Equal("1", await TextAsync("SELECT id FROM " + table + " WHERE name = 'produced'"));
        var identity = await IdentityAsync(table);
        if (Sqlite)
        {
            Assert.Contains("AUTOINCREMENT", identity, StringComparison.Ordinal);
            Assert.Equal(key == ColumnType.Int32, identity!.Contains("2147483647", StringComparison.Ordinal));
        }
        else Assert.Equal("YES", identity);
        var again = await CompareAsync(Target(after, existing, plain, table));
        Assert.True(again.Status == SchemaDiffStatus.NoOp, Show(again));
    }

    [SkippableFact(DisplayName = "AC-120-01 PostgreSQL identity sequences may not share a name with a requested table or another sequence; SQLite has none (QA round 3, F21)")]
    public async Task Sequence_names_are_unique_on_postgres()
    {
        var existing = "it_sd_existing_seq";
        var token = "it_sd_seq";
        var context = await ContextAsync();
        // it_sd_sq_y (key id) and it_sd_sq (key y_id) would both get it_sd_sq_y_id_seq; it_sd_sx_id_seq is the
        // sequence of it_sd_sx and also a requested table.
        var twin = EntityDescriptor.Of("Twin", "it_sd_sq", true)
            .Property("Id", "y_id", ColumnType.Int64, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .GeneratedKey();
        var after = OrmSchema.Of(token, Plain(existing), Generated("it_sd_sq_y", ColumnType.Int64), twin,
            Generated("it_sd_sx", ColumnType.Int64), Plain("it_sd_sx_id_seq"));
        await context.MigrateAsync(OrmSchema.Of(token, Plain(existing)).Contributions());

        var report = await CompareAsync(Target(after, existing, "it_sd_sq_y", "it_sd_sq", "it_sd_sx", "it_sd_sx_id_seq"));

        var refused = report.Changes.Where(c => c.Category == "unsupported-create-effects").Select(c => c.Object.Table)
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(Sqlite ? [] : ["it_sd_sq", "it_sd_sq_y", "it_sd_sx", "it_sd_sx_id_seq"], refused);
        Assert.True(Sqlite == (report.Status == SchemaDiffStatus.Changes), Show(report));
    }

    [SkippableFact(DisplayName = "AC-120-01 an int identity table compared against a long identity target is a change on both engines (QA round 3, F22)")]
    public async Task An_int_identity_is_not_a_long_one()
    {
        var table = "it_sd_range";
        await (await ContextAsync()).MigrateAsync(OrmSchema.Of(table, Generated(table, ColumnType.Int32)).Contributions());

        var report = await CompareAsync(Target(OrmSchema.Of(table, Generated(table, ColumnType.Int64)), table));

        Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
        Assert.Equal(Sqlite, report.Changes.Any(c => c.Category == "identity-range"));
    }

    [SkippableTheory(DisplayName = "AC-120-01 adding a column to an identity table is ManualRequired on PostgreSQL and for an int identity on SQLite (QA round 3, F19)")]
    [InlineData(ColumnType.Int64)]
    [InlineData(ColumnType.Int32)]
    public async Task Adding_a_column_to_an_identity_table(ColumnType key)
    {
        var table = "it_sd_add_" + key.ToString().ToLowerInvariant();
        await (await ContextAsync()).MigrateAsync(OrmSchema.Of(table, Generated(table, key)).Contributions());
        var wider = EntityDescriptor.Of("Wider" + table, table, true)
            .Property("Id", "id", key, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("Extra", "extra", ColumnType.Text, true, false)
            .GeneratedKey();

        var report = await CompareAsync(Target(OrmSchema.Of(table, wider), table));

        var expected = Sqlite && key == ColumnType.Int64 ? SchemaDiffStatus.Changes : SchemaDiffStatus.ManualRequired;
        Assert.True(report.Status == expected, Show(report));
    }

    [SkippableFact(DisplayName = "AC-120-01 a generated-key table whose PostgreSQL sequence name would be truncated is refused there and created on SQLite")]
    public async Task A_long_identity_name_is_refused_on_postgres()
    {
        var existing = "it_sd_existing_long";
        var table = "it_sd_" + new string('l', 52);
        var context = await ContextAsync();
        var after = OrmSchema.Of("it_sd_long", Plain(existing), Generated(table, ColumnType.Int64));
        await context.MigrateAsync(OrmSchema.Of("it_sd_long", Plain(existing)).Contributions());

        var report = await CompareAsync(Target(after, existing, table));

        Assert.Equal(Sqlite, report.Status == SchemaDiffStatus.Changes);
        Assert.Equal(!Sqlite, report.Changes.Any(c => c.Object.Table == table && c.Category == "unsupported-create-effects"));
    }
}

public sealed class SqliteGeneratedKeySchemaDiffTests(SqliteEngine engine) : GeneratedKeySchemaDiffTests<SqliteEngine>(engine);

public sealed class PostgresGeneratedKeySchemaDiffTests(PostgresEngine engine) : GeneratedKeySchemaDiffTests<PostgresEngine>(engine);

// The same tests on a PostgreSQL engine whose database holds 200 applied versions (0050_busy_history_*, below the
// recipe prefix 0099_). The test body passes because it uses a database of its own; the engine database body would
// fail on every run with LimitExceeded at SchemaSourceBuilder.Finish, and with HistoryMismatch instead if the
// versions sorted above 0099_ (ORML-519).
public sealed class PostgresBusyHistorySchemaDiffTests(BusyHistoryPostgresEngine engine)
    : GeneratedKeySchemaDiffTests<BusyHistoryPostgresEngine>(engine);
