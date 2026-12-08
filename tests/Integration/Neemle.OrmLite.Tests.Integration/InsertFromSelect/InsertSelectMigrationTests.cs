using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;
using static Neemle.OrmLite.Tests.Integration.InsertFromSelect.Sel;

namespace Neemle.OrmLite.Tests.Integration.InsertFromSelect;

// ORML-285 I6 on a real engine: the op through the migration runner. It runs in declared order inside its migration's unit, a later
// migration sees the rows of an earlier one, AddColumn, InsertSelect and AlterColumn NOT NULL in one Up leave the rows and the
// constraint (on SQLite through the table rebuild), no Down is derived (a hand-written Down reverts the rows), and every failing
// row rolls the whole unit back and records no version with the DRIVER's exception: the kind of a migration statement is Ddl.
public sealed class InsertSelectMigrationTests
{
    [SkippableTheory(DisplayName = "ORML-285 AC18 a later migration version sees the rows an earlier one inserted, and each version is recorded in the unit that ran it")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_second_version_sees_the_first(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);

        await db.RunAsync("9001_copy", b => b.InsertSelect("sel_tgt", Cols("id", "label"), SelectSource.From("sel_src", "s").Select(Q("s", "id"), Q("s", "kind"))));
        await db.RunAsync("9002_again", b => b
            .CreateTable("sel_second", t => t.Column("id", ColumnType.Int64).Column("label", ColumnType.Text))
            .InsertSelect("sel_second", Cols("id", "label"), SelectSource.From("sel_tgt", "t").Select(Q("t", "id"), ColumnValue.Lower(ColumnValue.Coalesce(Q("t", "label"), T("?")))).Where(ColumnPredicate.Greater(Q("t", "id"), I(3)))));

        Assert.Equal(Sorted("4|z", "5|x"), await RowsAsync(db, "sel_second", "id", "label"));
        Assert.True(await db.VersionRecordedAsync("9001_copy"));
        Assert.True(await db.VersionRecordedAsync("9002_again"));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC18 AddColumn, InsertSelect and AlterColumn NOT NULL in one Up leave the rows and the constraint, which on SQLite means the rebuild keeps the inserted rows")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Add_insert_and_alter_in_one_migration(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);
        await db.ApplyAsync(b => b.CreateTable("mig_fill", t => t.Column("id", ColumnType.Int64, false, true).Column("tag", ColumnType.Text)));

        await db.RunAsync("9003_fill", b => b
            .AddColumn("mig_fill", "extra", ColumnType.Text)
            .InsertSelect("mig_fill", Cols("id", "tag", "extra"), SelectSource.From("sel_src", "s").Select(Q("s", "id"), Q("s", "kind"), ColumnValue.Coalesce(Q("s", "name"), T("anon"))))
            .AlterColumn("mig_fill", "extra", c => c.SetNotNull()));

        Assert.Equal(Sorted("1|x|Ann", "2|y|bob", "3|x|anon", "4|z|Dan", "5|x|ann"), await RowsAsync(db, "mig_fill", "id", "tag", "extra"));
        Assert.True(await db.VersionRecordedAsync("9003_fill"));
        // The constraint is there: a NULL is refused by the engine afterwards.
        await Assert.ThrowsAnyAsync<DbException>(() => db.ApplyAsync(b => b.InsertSelect(
            "mig_fill", Cols("id", "extra"), SelectSource.From("sel_src", "s").Select(I(50), ColumnValue.NullLiteral()).Where(Eq(Q("s", "id"), I(1))))));
        Assert.Equal(5, await db.CountAsync("mig_fill"));
    }

    // Each failing row: what the engine refuses, in the second op of a migration whose first op already created a table.
    public static TheoryData<string, string> Failures() => new()
    {
        { "sqlite", "not null" }, { "postgres", "not null" },
        { "sqlite", "unique" }, { "postgres", "unique" },
        { "sqlite", "check" }, { "postgres", "type" },
    };

    [SkippableTheory(DisplayName = "ORML-285 AC18 a failing row (NOT NULL, unique, a refused type or a CHECK) rolls the whole migration back, records no version, leaves the earlier migration committed and surfaces the driver's own exception")]
    [MemberData(nameof(Failures))]
    public async Task A_failing_row_rolls_the_migration_back(string engine, string kind)
    {
        await using var db = await Sel.SeedAsync(engine);
        await db.RunAsync("9001_seed", b => b.CreateTable("mig_seed", t => t.Column("id", ColumnType.Int64)));
        await db.Scratch.ExecuteAsync(kind switch
        {
            "not null" => "CREATE TABLE mig_bad (id bigint NOT NULL, label text NOT NULL)",
            "unique" => "CREATE TABLE mig_bad (id bigint PRIMARY KEY, label text)",
            "check" => "CREATE TABLE mig_bad (id bigint, label text CHECK (label <> 'z'))",
            _ => "CREATE TABLE mig_bad (id bigint, label integer)",
        });
        await db.Scratch.ExecuteAsync(kind == "type" ? "INSERT INTO mig_bad (id, label) VALUES (3, 7)" : "INSERT INTO mig_bad (id, label) VALUES (3, 'seed')");
        var before = await db.CountAsync("mig_bad");
        // Source rows by kind: a NULL label; a repeated id; a text that is no integer (PostgreSQL), or the value the CHECK refuses (SQLite).
        var source = kind switch
        {
            "not null" => SelectSource.From("sel_src", "s").Select(Q("s", "id"), Q("s", "name")),
            "unique" => SelectSource.From("sel_src", "s").Select(Q("s", "id"), Q("s", "name")),
            _ => SelectSource.From("sel_src", "s").Select(Q("s", "id"), Q("s", "kind")),
        };

        var error = await Record.ExceptionAsync(() => db.RunAsync("9002_fail", b => b
            .CreateTable("mig_never", t => t.Column("id", ColumnType.Int64))
            .InsertSelect("mig_bad", Cols("id", "label"), source)));

        Assert.NotNull(error);
        Assert.IsAssignableFrom<DbException>(error);
        Assert.IsNotType<ConstraintViolationException>(error);
        Assert.Equal(before, await db.CountAsync("mig_bad"));
        Assert.False(await db.VersionRecordedAsync("9002_fail"));
        Assert.True(await db.VersionRecordedAsync("9001_seed"));
        Assert.Null(await db.Scratch.ScalarAsync(engine == "sqlite"
            ? "SELECT name FROM sqlite_master WHERE name = 'mig_never'"
            : "SELECT tablename FROM pg_tables WHERE tablename = 'mig_never'"));
        Assert.Contains(db.Sink.Statements, s => s.Error is not null && s.Text.StartsWith("INSERT INTO \"mig_bad\" ", StringComparison.Ordinal));
        Assert.Contains(db.Sink.Transactions, t => t.Phase == TransactionPhase.Rollback);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC17 AC18 no Down is derived: a hand-written Down reverts the rows and the version, and reverting with none is refused by name and changes nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_written_down_reverts_the_rows(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);
        void Up(MigrationBuilder b) => b.InsertSelect("sel_tgt", Cols("id", "label"), SelectSource.From("sel_src", "s").Select(Q("s", "id"), Q("s", "kind")));
        void Down(MigrationBuilder b) => b.DeleteDataWhere("sel_tgt", ColumnPredicate.Always());
        var up = new MigrationBuilder(db.Db.Provider);
        Up(up);
        Assert.Null(MigrationOps.DeriveDown(up.Nodes));
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(up.Nodes[0]));

        await db.RunAsync("9004_copy", Up, Down);
        Assert.Equal(5, await db.CountAsync("sel_tgt"));

        await db.RevertAsync("9004_copy", up.Nodes, Down);
        Assert.Equal(0, await db.CountAsync("sel_tgt"));
        Assert.False(await db.VersionRecordedAsync("9004_copy"));

        await db.RunAsync("9005_again", Up);
        var refusal = await Record.ExceptionAsync(() => db.RevertAsync("9005_again", up.Nodes, null));
        Assert.IsType<InvalidOperationException>(refusal);
        Assert.Equal(5, await db.CountAsync("sel_tgt"));
        Assert.True(await db.VersionRecordedAsync("9005_again"));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC18 each InsertSelect is one Ddl statement event whose row count is the rows inserted, in the order the operations are declared")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task One_event_per_op_in_order(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);

        await db.ApplyAsync(b => b
            .InsertSelect("sel_tgt", Cols("id"), SelectSource.From("sel_src", "s").Select(Q("s", "id")).Where(Eq(Q("s", "kind"), T("x"))))
            .InsertSelect("sel_tgt", Cols("n"), SelectSource.From("sel_oth", "o").Select(Q("o", "id"))));

        var events = Inserts(db, "sel_tgt");
        Assert.Equal([3, 4], events.Select(e => e.RowsAffected ?? -1).ToArray());
        Assert.All(events, e => Assert.Equal(StatementKind.Ddl, e.Kind));
        Assert.True(events[0].Text.Contains("\"id\")", StringComparison.Ordinal) && events[1].Text.Contains("(\"n\")", StringComparison.Ordinal));
    }
}
