using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.DataOps;

// ORML-284 I5, I6 and I8 on a real engine: a migration does not change the rows of a table the library keeps for itself, a
// user table that row history tracks is not owned and its history rows are written, a delete's foreign key actions are part of
// its statement and not counted, and the refusals of the builder, the name limit and the SQLite fold hold on live Validate.
public sealed class DataOpGuardTests
{
    private static readonly Guid Row = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [SkippableTheory(DisplayName = "ORML-284 AC5 UpdateData and DeleteData by predicate on a library-owned table are refused by name before any statement ran, and the history is unchanged")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Owned_tables_are_refused_live(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        await db.RunAsync("9001_first", b => b.CreateTable("dop_g", t => t.Column("id", ColumnType.Int64, false, true)));
        var history = await db.Scratch.ScalarAsync("SELECT count(*) FROM schema_migrations");
        var tables = engine == "sqlite"
            ? new[] { "schema_migrations", "row_history", "orm_object_markers", "SCHEMA_MIGRATIONS", "Orm_Object_Markers" }
            : ["schema_migrations", "row_history"];

        foreach (var table in tables)
        {
            var seen = db.Sink.Statements.Count;
            var update = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() =>
                db.RunAsync("9002_owned", b => b.UpdateData(table, [Set("version", T("x"))], ColumnPredicate.Always())));
            var delete = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() =>
                db.RunAsync("9003_owned", b => b.DeleteData(table, ColumnPredicate.Always())));

            Assert.Equal(table, update.Name);
            Assert.Equal(engine, update.Provider);
            Assert.Contains("cannot change its rows with UpdateData", update.Message, StringComparison.Ordinal);
            Assert.Contains("cannot change its rows with DeleteDataWhere", delete.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(db.Sink.Statements.Skip(seen), s => s.Text.StartsWith("UPDATE ", StringComparison.Ordinal) || s.Text.StartsWith("DELETE ", StringComparison.Ordinal));
        }

        Assert.Equal(history, await db.Scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
        Assert.False(await db.VersionRecordedAsync("9002_owned"));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC5 a user table that row history tracks is not owned: the ops run and its history rows are written")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_tracked_user_table_is_not_owned(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(
            new CreateTable("dop_h", NodeList.Of(
            [
                new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
                new ColumnDef("name", new TypeRef(ColumnType.Text)),
                new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp)),
            ])),
            RowHistoryDdl.Install([new RowHistoryTable("dop_h", "id", "deleted_at", "", [])]));
        await db.ApplyAsync(b => b.InsertData("dop_h", ["id", "name"], [Row, "a"]));
        Assert.Equal("0", await db.Scratch.ScalarAsync("SELECT count(*) FROM row_history WHERE source_table = 'dop_h'"));

        await db.ApplyAsync(b => b.UpdateData("dop_h", [Set("name", T("b"))], ColumnPredicate.Equal(C("id"), ColumnValue.Uuid(Row))));
        Assert.Equal("1", await db.Scratch.ScalarAsync("SELECT count(*) FROM row_history WHERE source_table = 'dop_h'"));

        // The delete trigger of row history drops the history of a row that is hard deleted: the trigger fired.
        await db.ApplyAsync(b => b.DeleteData("dop_h", ColumnPredicate.Always()));
        Assert.Equal("0", await db.Scratch.ScalarAsync("SELECT count(*) FROM row_history WHERE source_table = 'dop_h'"));
        Assert.Equal(0, await db.CountAsync("dop_h"));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC7 the rows a foreign key action removes are part of the delete and are not counted; a restricting key rolls the unit back")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Foreign_key_actions_are_not_counted(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        await db.Scratch.ExecuteAsync("CREATE TABLE dop_p (id integer PRIMARY KEY, n integer)");
        await db.Scratch.ExecuteAsync("CREATE TABLE dop_c (id integer PRIMARY KEY, pid integer NOT NULL REFERENCES dop_p (id) ON DELETE CASCADE)");
        await db.Scratch.ExecuteAsync("CREATE TABLE dop_r (id integer PRIMARY KEY, pid integer NOT NULL REFERENCES dop_p (id))");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_p (id, n) VALUES (1, 0), (2, 0), (3, 0)");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_c (id, pid) VALUES (1, 1), (2, 1), (3, 1), (4, 2)");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_r (id, pid) VALUES (1, 3)");

        await db.ApplyAsync(b => b.DeleteData("dop_p", ColumnPredicate.In(C("id"), I(1), I(2))));

        Assert.Equal(2, Assert.Single(db.Ops("DELETE")).RowsAffected);
        Assert.Equal("0", await db.Scratch.ScalarAsync("SELECT count(*) FROM dop_c"));

        var error = await Record.ExceptionAsync(() => db.ApplyAsync(b => b
            .UpdateData("dop_p", [Set("n", I(9))], ColumnPredicate.Always())
            .DeleteData("dop_p", IdIs(3))));
        Assert.NotNull(error);
        Assert.Equal("1", await db.Scratch.ScalarAsync("SELECT count(*) FROM dop_p"));
        Assert.Equal("0", await db.Scratch.ScalarAsync("SELECT n FROM dop_p WHERE id = 3"));
    }

    private static string Long(int bytes) => new('x', bytes);

    [SkippableTheory(DisplayName = "ORML-284 AC4 a name over 63 bytes is refused by kind on PostgreSQL before any statement and passes on SQLite; SQLite refuses a/A duplicate SET columns and PostgreSQL does not")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Names_are_held_to_the_engines_rules(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        // SQLite reads a and A as one column, so the table it holds has only one of them.
        await db.ApplyAsync(b =>
        {
            b.CreateTable("dop_n", t => t.Column("id", ColumnType.Int64, false, true).Column("a", ColumnType.Int32).Column(Long(60), ColumnType.Int32));
            if (engine == "postgres") b.AddColumn("dop_n", "A", ColumnType.Int32);
        });
        var seen = db.Sink.Statements.Count;

        if (engine == "postgres")
        {
            var table = await Assert.ThrowsAsync<IdentifierTooLongException>(() => db.ApplyAsync(b => b.DeleteData(Long(64), ColumnPredicate.Always())));
            var set = await Assert.ThrowsAsync<IdentifierTooLongException>(() => db.ApplyAsync(b => b.UpdateData("dop_n", [Set(Long(64), I(1))], ColumnPredicate.Always())));
            var read = await Assert.ThrowsAsync<IdentifierTooLongException>(() => db.ApplyAsync(b => b.DeleteData("dop_n", ColumnPredicate.IsNull(C(Long(64))))));
            Assert.Equal(("table", "column", "column"), (table.Kind, set.Kind, read.Kind));
            Assert.DoesNotContain(db.Sink.Statements.Skip(seen), s => s.Kind == StatementKind.Ddl);
            await db.ApplyAsync(b => b.UpdateData("dop_n", [Set("a", I(1)), Set("A", I(2))], ColumnPredicate.Always()));
            return;
        }

        var fold = await Assert.ThrowsAsync<NotSupportedException>(() => db.ApplyAsync(b => b.UpdateData("dop_n", [Set("a", I(1)), Set("A", I(2))], ColumnPredicate.Always())));
        Assert.Contains("'a'", fold.Message, StringComparison.Ordinal);
        Assert.Contains("'A'", fold.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(db.Sink.Statements.Skip(seen), s => s.Kind == StatementKind.Ddl);

        // SQLite states no limit: a table and a column of 64 bytes are written and read as they are.
        await db.ApplyAsync(b => b
            .CreateTable(Long(64), t => t.Column("id", ColumnType.Int64, false, true).Column(Long(64), ColumnType.Int32))
            .InsertData(Long(64), ["id", Long(64)], [1L, 1], [2L, null]));
        await db.ApplyAsync(b => b
            .UpdateData(Long(64), [Set(Long(64), I(5))], ColumnPredicate.IsNull(C(Long(64))))
            .DeleteData(Long(64), IdIs(1)));
        Assert.Equal(new SortedDictionary<long, string> { [2] = "5" }, await db.SnapshotAsync(Long(64), Long(64)));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC3 every refusal of the builders is raised at the call with the argument's name and records no operation, on a builder of either provider")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_call_refusals_hold(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        var builder = new MigrationBuilder(db.Db.Provider);
        var one = new[] { Set("a", I(1)) };

        Assert.Equal("table", Assert.Throws<ArgumentNullException>(() => builder.UpdateData(null!, one, ColumnPredicate.Always())).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentNullException>(() => builder.DeleteData(null!, ColumnPredicate.Always())).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentException>(() => builder.UpdateData(" ", one, ColumnPredicate.Always())).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentException>(() => builder.DeleteData("a\0b", ColumnPredicate.Always())).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentException>(() => builder.DeleteData("a\uD83D", ColumnPredicate.Always())).ParamName);
        Assert.Equal("set", Assert.Throws<ArgumentNullException>(() => builder.UpdateData("t", null!, ColumnPredicate.Always())).ParamName);
        Assert.Equal("set", Assert.Throws<ArgumentException>(() => builder.UpdateData("t", [], ColumnPredicate.Always())).ParamName);
        Assert.Equal("set[1]", Assert.Throws<ArgumentNullException>(() => builder.UpdateData("t", [one[0], null!], ColumnPredicate.Always())).ParamName);
        Assert.Equal("set", Assert.Throws<ArgumentException>(() => builder.UpdateData("t", [one[0], Set("a", I(2))], ColumnPredicate.Always())).ParamName);
        Assert.Equal("where", Assert.Throws<ArgumentNullException>(() => builder.UpdateData("t", one, null!)).ParamName);
        Assert.Equal("where", Assert.Throws<ArgumentNullException>(() => builder.DeleteData("t", (ColumnPredicate)null!)).ParamName);
        Assert.Equal("column", Assert.Throws<ArgumentNullException>(() => Set(null!, I(1))).ParamName);
        Assert.Equal("column", Assert.Throws<ArgumentException>(() => Set("", I(1))).ParamName);
        Assert.Equal("value", Assert.Throws<ArgumentNullException>(() => Set("a", null!)).ParamName);
        Assert.Empty(builder.Nodes);
        Assert.False(ColumnAssignment.Set("a", I(1)).Equals(null));
        Assert.Equal(Set("a", I(1)).GetHashCode(), Set("a", I(1)).GetHashCode());
        Assert.Equal(Set("a", I(1)), Set("a", I(1)));
        Assert.NotEqual(Set("a", I(1)).ToString(), Set("b", I(1)).ToString());
        Assert.False(Set("a", I(1)).Equals((object)"a"));
    }

    [Fact(DisplayName = "ORML-284 S1 SQLite plans both recorded nodes as plain statements, so a migration of either op does not rebuild a table")]
    public void Sqlite_plans_both_nodes_as_statements()
    {
        var nodes = new MigrationBuilder(Neemle.OrmLite.Sqlite.SqliteProvider.Instance)
            .UpdateData("t", [Set("a", I(1))], ColumnPredicate.Always())
            .DeleteData("t", ColumnPredicate.Always()).Nodes;

        Assert.All(nodes, n => Assert.Equal(Neemle.OrmLite.Sqlite.Disposition.Statement, Neemle.OrmLite.Sqlite.SqliteDispositions.Of(n)));
    }
}
