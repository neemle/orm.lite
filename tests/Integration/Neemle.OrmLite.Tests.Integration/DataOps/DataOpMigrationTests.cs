using System.Data.Common;
using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.DataOps;

// ORML-284 I3 and I4 on a real engine: both ops through the migration runner. No Down is derived, a hand-written Down reverts
// the rows, and every failure of an op (a violated constraint, an unknown column, a refused type) rolls back the whole unit
// and records no version while the earlier migration stays committed. Inside a migration the failure is the DRIVER's exception
// (the kind of a migration statement is Ddl); through the executor it is ConstraintViolationException (I7).
public sealed class DataOpMigrationTests
{
    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.RunAsync("9001_seed", b => b
            .CreateTable("dop_m", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("u", ColumnType.Int32)
                .Column("v", ColumnType.Int32)
                .Column("name", ColumnType.Text, false))
            .CreateUniqueIndex("uq_dop_m_u", "dop_m", "u")
            .InsertData("dop_m", ["id", "u", "v", "name"], [1L, 1, 10, "a"], [2L, 2, 20, "b"], [3L, 3, 30, "c"]));
        return db;
    }

    private static readonly string[] Columns = ["u", "v", "name"];

    [SkippableTheory(DisplayName = "ORML-284 AC6 a hand-written Down made of the two ops reverts the rows on both engines, and the revert removes the version")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_written_down_reverts_the_rows(string engine)
    {
        await using var db = await SeedAsync(engine);
        var before = await db.SnapshotAsync("dop_m", Columns);
        void Up(MigrationBuilder b) => b
            .UpdateData("dop_m", [Set("name", T("changed")), Set("v", I(0))], ColumnPredicate.Greater(C("v"), I(10)))
            .DeleteDataWhere("dop_m", ColumnPredicate.Equal(C("name"), T("a")));
        void Down(MigrationBuilder b) => b
            .InsertData("dop_m", ["id", "u", "v", "name"], [1L, 1, 10, "a"])
            .UpdateData("dop_m", [Set("name", T("b")), Set("v", I(20))], IdIs(2))
            .UpdateData("dop_m", [Set("name", T("c")), Set("v", I(30))], IdIs(3));

        await db.RunAsync("9002_change", Up, Down);

        Assert.Equal("changed|0", string.Join("|", (await db.SnapshotAsync("dop_m", "name", "v"))[2].Split('|')[0..2]));
        Assert.True(await db.VersionRecordedAsync("9002_change"));

        var up = new MigrationBuilder(db.Db.Provider);
        Up(up);
        await db.RevertAsync("9002_change", up.Nodes, Down);

        Assert.Equal(before, await db.SnapshotAsync("dop_m", Columns));
        Assert.False(await db.VersionRecordedAsync("9002_change"));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC6 reverting a migration of either op with no Down is refused by name and changes nothing; a migration declared Irreversible is refused as one")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Revert_without_a_down_is_refused(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.RunAsync("9002_change", b => b
            .UpdateData("dop_m", [Set("v", I(1))], ColumnPredicate.Always())
            .DeleteDataWhere("dop_m", IdIs(3)));
        var after = await db.SnapshotAsync("dop_m", Columns);
        var nodes = new MigrationBuilder(db.Db.Provider)
            .UpdateData("dop_m", [Set("v", I(1))], ColumnPredicate.Always())
            .DeleteDataWhere("dop_m", IdIs(3)).Nodes;

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => db.RevertAsync("9002_change", nodes, null));
        var irreversible = await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.RevertAsync(
            db.Db.DataSource, db.Db.Provider, MigrationContribution.Of("9002_change", Reversibility.Irreversible, nodes)));

        Assert.Contains("none can be derived", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Irreversible", irreversible.Message, StringComparison.Ordinal);
        Assert.Equal(after, await db.SnapshotAsync("dop_m", Columns));
        Assert.True(await db.VersionRecordedAsync("9002_change"));
    }

    // Each failing statement: what the engine refuses, run as the SECOND op of a migration whose first op already changed a row.
    public static TheoryData<string, string> Failures() => new()
    {
        { "sqlite", "unique" }, { "postgres", "unique" },
        { "sqlite", "not null" }, { "postgres", "not null" },
        { "sqlite", "unknown column" }, { "postgres", "unknown column" },
        { "sqlite", "type" }, { "postgres", "type" },
    };

    private static ColumnAssignment Violation(string kind, string table) => kind switch
    {
        "unique" => Set("u", I(1)),
        "not null" => Set("name", ColumnValue.NullLiteral()),
        "unknown column" => Set("no_such_column", I(1)),
        _ => Set("n", T("not a number")),
    };

    [SkippableTheory(DisplayName = "ORML-284 AC7 a failing UpdateData as the second op rolls back the first op of its migration, records no version, leaves the earlier migration committed, and surfaces the driver's own exception")]
    [MemberData(nameof(Failures))]
    public async Task A_failing_update_rolls_the_migration_back(string engine, string kind)
    {
        await using var db = await SeedAsync(engine);
        // A type the engine refuses: PostgreSQL always; SQLite only on a STRICT table (plain affinity would accept the text).
        await db.Scratch.ExecuteAsync(engine == "sqlite"
            ? "CREATE TABLE dop_strict (id INTEGER PRIMARY KEY, n INTEGER NOT NULL) STRICT"
            : "CREATE TABLE dop_strict (id bigint PRIMARY KEY, n integer NOT NULL)");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_strict (id, n) VALUES (1, 1)");
        var table = kind == "type" ? "dop_strict" : "dop_m";
        var seeded = await db.SnapshotAsync("dop_m", Columns);
        var strict = await db.SnapshotAsync("dop_strict", "n");

        var error = await Record.ExceptionAsync(() => db.RunAsync("9002_fail", b => b
            .UpdateData("dop_m", [Set("v", I(999))], IdIs(1))
            .UpdateData(table, [Violation(kind, table)], ColumnPredicate.Always())));

        Assert.NotNull(error);
        Assert.IsAssignableFrom<DbException>(error);
        Assert.IsNotType<ConstraintViolationException>(error);
        Assert.Equal(seeded, await db.SnapshotAsync("dop_m", Columns));
        Assert.Equal(strict, await db.SnapshotAsync("dop_strict", "n"));
        Assert.False(await db.VersionRecordedAsync("9002_fail"));
        Assert.True(await db.VersionRecordedAsync("9001_seed"));
        Assert.Equal(3, await db.CountAsync("dop_m"));
        // The statement that failed carries the error in its event, and its unit is rolled back.
        Assert.Contains(db.Sink.Statements, s => s.Error is not null && s.Text.StartsWith("UPDATE ", StringComparison.Ordinal));
        Assert.Contains(db.Sink.Transactions, t => t.Phase == TransactionPhase.Rollback);
    }

    [SkippableTheory(DisplayName = "ORML-284 AC7 a failing DeleteData rolls back an earlier UpdateData of its migration and records no version")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_failing_delete_rolls_the_migration_back(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.Scratch.ExecuteAsync("CREATE TABLE dop_kid (id integer PRIMARY KEY, mid integer NOT NULL REFERENCES dop_m (id))");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_kid (id, mid) VALUES (1, 1)");
        var seeded = await db.SnapshotAsync("dop_m", Columns);

        var error = await Record.ExceptionAsync(() => db.RunAsync("9002_fail", b => b
            .UpdateData("dop_m", [Set("v", I(999))], ColumnPredicate.Always())
            .DeleteDataWhere("dop_m", IdIs(1))));

        Assert.IsAssignableFrom<DbException>(error);
        Assert.Equal(seeded, await db.SnapshotAsync("dop_m", Columns));
        Assert.False(await db.VersionRecordedAsync("9002_fail"));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC7 a later migration's failure leaves the earlier migrations committed and the run stops there")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Earlier_migrations_stay_committed(string engine)
    {
        await using var db = await SeedAsync(engine);
        var good = new MigrationBuilder(db.Db.Provider).UpdateData("dop_m", [Set("v", I(1))], IdIs(1)).Nodes;
        var bad = new MigrationBuilder(db.Db.Provider).UpdateData("dop_m", [Set("u", I(1))], ColumnPredicate.Always()).Nodes;

        await Assert.ThrowsAnyAsync<DbException>(() => MigrationRunner.RunAsync(db.Db.DataSource, db.Db.Provider,
        [
            MigrationContribution.Of("9002_good", Reversibility.Irreversible, good),
            MigrationContribution.Of("9003_bad", Reversibility.Irreversible, bad),
            MigrationContribution.Of("9004_never", Reversibility.Irreversible, good),
        ]));

        Assert.True(await db.VersionRecordedAsync("9002_good"));
        Assert.False(await db.VersionRecordedAsync("9003_bad"));
        Assert.False(await db.VersionRecordedAsync("9004_never"));
        Assert.Equal("1", (await db.SnapshotAsync("dop_m", "v"))[1]);
    }
}
