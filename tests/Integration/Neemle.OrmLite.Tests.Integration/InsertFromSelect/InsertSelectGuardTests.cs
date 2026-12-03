using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;
using static Neemle.OrmLite.Tests.Integration.InsertFromSelect.Sel;

namespace Neemle.OrmLite.Tests.Integration.InsertFromSelect;

// ORML-285 I5 and I8 on a real engine: a library table is refused as a target before any statement of the unit and nothing is
// written, a library table works as a source, the identifier limit and the SQLite case fold are held live through Validate, and
// every refusal of the builders is raised at the call with the argument's name (the Unit tier states each once; this tier shows
// the same calls refused with a real provider behind the builder).
public sealed class InsertSelectGuardTests
{
    private static string Long(int bytes) => new('x', bytes);

    [SkippableTheory(DisplayName = "ORML-285 AC15 an InsertSelect into schema_migrations or row_history is refused by name before any statement of its unit, an earlier operation of the same unit is not applied and nothing is written")]
    [InlineData("sqlite", "schema_migrations")]
    [InlineData("postgres", "schema_migrations")]
    [InlineData("sqlite", "row_history")]
    [InlineData("postgres", "row_history")]
    public async Task A_library_table_is_refused_as_a_target(string engine, string table)
    {
        await using var db = await Sel.SeedAsync(engine);
        await db.RunAsync("9001_first", b => b.CreateTable("guard_probe", t => t.Column("id", ColumnType.Int64)));
        var seen = db.Sink.Statements.Count;
        var versions = await db.CountAsync("schema_migrations");

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => db.ApplyAsync(b => b
            .CreateTable("guard_not_made", t => t.Column("id", ColumnType.Int64))
            .InsertSelect(table, Cols("version"), SelectSource.From("sel_src", "s").Select(Q("s", "kind")))));

        Assert.Equal(table, refusal.Name);
        Assert.Contains("rows", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(db.Sink.Statements.Skip(seen), s => s.Kind == StatementKind.Ddl);
        Assert.Equal(versions, await db.CountAsync("schema_migrations"));
        Assert.Null(await db.Scratch.ScalarAsync(engine == "sqlite"
            ? "SELECT name FROM sqlite_master WHERE name = 'guard_not_made'"
            : "SELECT tablename FROM pg_tables WHERE tablename = 'guard_not_made'"));
    }

    [SkippableFact(DisplayName = "ORML-285 AC15 SQLite's object-marker table is refused too, in any ASCII case, and the refusal is before any statement")]
    public async Task The_marker_table_is_refused_on_sqlite()
    {
        await using var db = await Sel.SeedAsync("sqlite");

        foreach (var table in new[] { "orm_object_markers", "ORM_OBJECT_MARKERS" })
            Assert.Equal(table, (await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => db.ApplyAsync(b => b.InsertSelect(
                table, Cols("kind"), SelectSource.From("sel_src", "s").Select(Q("s", "kind")))))).Name);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC15 a library table works as a SOURCE: its rows are copied, and InsertData and the runner's own history writes are unchanged")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_library_table_is_a_source(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);
        await db.RunAsync("9001_first", b => b.CreateTable("guard_probe", t => t.Column("id", ColumnType.Int64)));
        await db.RunAsync("9002_second", b => b.CreateTable("guard_probe2", t => t.Column("id", ColumnType.Int64)));
        await db.ApplyAsync(b => b.CreateTable("guard_copy", t => t.Column("v", ColumnType.Text)));

        await db.ApplyAsync(b => b.InsertSelect(
            "guard_copy", Cols("v"), SelectSource.From("schema_migrations", "m").Select(Q("m", "version")).Where(ColumnPredicate.Greater(Q("m", "version"), T("9000")))));

        Assert.Equal(Sorted("9001_first", "9002_second"), await RowsAsync(db, "guard_copy", "v"));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC16 PostgreSQL refuses a name over 63 bytes by kind before any statement, in the target, a column, the source, an alias and a join; SQLite states no limit and runs the same")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_name_limit(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);
        var seen = db.Sink.Statements.Count;
        (string Kind, Func<MigrationBuilder, MigrationBuilder> Op)[] cases =
        [
            ("table", b => b.InsertSelect(Long(64), Cols("a"), SelectSource.From("sel_src", "s").Select(Q("s", "id")))),
            ("column", b => b.InsertSelect("sel_tgt", Cols(Long(64)), SelectSource.From("sel_src", "s").Select(Q("s", "id")))),
            ("table", b => b.InsertSelect("sel_tgt", Cols("id"), SelectSource.From(Long(64), "s").Select(Q("s", "id")))),
            ("alias", b => b.InsertSelect("sel_tgt", Cols("id"), SelectSource.From("sel_src", Long(64)).Select(Q(Long(64), "id")))),
            ("column", b => b.InsertSelect("sel_tgt", Cols("id"), SelectSource.From("sel_src", "s").Select(Q("s", Long(64))))),
            ("table", b => b.InsertSelect("sel_tgt", Cols("id"), SelectSource.From("sel_src", "s").InnerJoin(Long(64), "o", ColumnPredicate.Always()).Select(Q("s", "id")))),
            ("column", b => b.InsertSelect("sel_tgt", Cols("id"), SelectSource.From("sel_src", "s").Select(Q("s", "id")), Cols(Long(64)))),
        ];

        foreach (var (kind, op) in cases)
        {
            var nodes = op(new MigrationBuilder(db.Db.Provider)).Nodes;
            if (engine == "postgres")
            {
                var refusal = await Assert.ThrowsAsync<IdentifierTooLongException>(() => db.ApplyAsync(nodes.ToArray()));
                Assert.Equal((kind, 63), (refusal.Kind, refusal.Limit));
            }
            else
                DdlCompiler.Validate(nodes[0], db.Db.Provider);
        }
        Assert.DoesNotContain(db.Sink.Statements.Skip(seen), s => s.Kind == StatementKind.Ddl);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC16 SQLite refuses target columns or a conflict key that name a and A before the unit, and PostgreSQL reads them as two columns")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_sqlite_fold(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);
        var two = new MigrationBuilder(db.Db.Provider)
            .InsertSelect("sel_tgt", Cols("label", "LABEL"), SelectSource.From("sel_src", "s").Select(Q("s", "kind"), Q("s", "kind"))).Nodes;
        var seen = db.Sink.Statements.Count;

        if (engine == "sqlite")
        {
            var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => db.ApplyAsync(two.ToArray()));
            Assert.Contains("'label'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("'LABEL'", refusal.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(db.Sink.Statements.Skip(seen), s => s.Kind == StatementKind.Ddl);
            return;
        }

        // PostgreSQL has no column LABEL: the unit fails with the engine's error, which is not the library's refusal.
        var error = await Record.ExceptionAsync(() => db.ApplyAsync(two.ToArray()));
        Assert.NotNull(error);
        Assert.IsNotType<NotSupportedException>(error);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC5 AC8 AC16 every refusal of the builders is raised at the call with the argument's name and records no operation, on a builder of either provider")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_call_refusals_hold(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);
        var builder = new MigrationBuilder(db.Db.Provider);
        var source = SelectSource.From("sel_src", "s").Select(Q("s", "id"));

        Assert.Equal("table", Assert.Throws<ArgumentNullException>(() => builder.InsertSelect(null!, Cols("a"), source)).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentException>(() => builder.InsertSelect(" ", Cols("a"), source)).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentException>(() => builder.InsertSelect("a\0b", Cols("a"), source)).ParamName);
        Assert.Equal("columns", Assert.Throws<ArgumentNullException>(() => builder.InsertSelect("t", null!, source)).ParamName);
        Assert.Equal("columns", Assert.Throws<ArgumentException>(() => builder.InsertSelect("t", Cols(), source)).ParamName);
        Assert.Equal("columns[1]", Assert.Throws<ArgumentNullException>(() => builder.InsertSelect("t", ["a", null!], source)).ParamName);
        Assert.Equal("columns", Assert.Throws<ArgumentException>(() => builder.InsertSelect("t", Cols("a", "a"), source)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => builder.InsertSelect("t", Cols("a"), null!)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentException>(() => builder.InsertSelect("t", Cols("a"), SelectSource.From("sel_src", "s"))).ParamName);
        var count = Assert.Throws<ArgumentException>(() => builder.InsertSelect("t", Cols("a", "b"), source));
        Assert.Contains("1 term(s)", count.Message, StringComparison.Ordinal);
        Assert.Contains("2 target column(s)", count.Message, StringComparison.Ordinal);
        Assert.Equal("conflictKey", Assert.Throws<ArgumentException>(() => builder.InsertSelect("t", Cols("a"), source, Cols())).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => SelectSource.From("sel_src", "select")).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => SelectSource.From("sel_src", "s; DROP TABLE sel_src")).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => SelectSource.From("sel_src", "s").InnerJoin("sel_oth", "S", ColumnPredicate.Always())).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentException>(() => ColumnValue.Column("where", "id")).ParamName);
        Assert.Throws<InvalidOperationException>(() => source.Select(I(1)));
        Assert.Throws<InvalidOperationException>(() => source.Where(ColumnPredicate.Always()).Where(ColumnPredicate.Always()));
        Assert.Throws<InvalidOperationException>(() => source.Distinct().Distinct());
        Assert.Empty(builder.Nodes);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC20 hostile text in a table, column, alias-qualified column or literal is data on both engines: nothing is dropped, the hostile name is created and read as one name")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Hostile_text_is_data(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        const string Table = "t\"; DROP TABLE victim; --";
        const string Column = "c\"; DROP TABLE victim; --";
        await db.ApplyAsync(b => b
            .CreateTable("victim", t => t.Column("id", ColumnType.Int64))
            .CreateTable(Table, t => t.Column(Column, ColumnType.Text))
            .CreateTable("hostile_src", t => t.Column(Column, ColumnType.Text))
            .InsertData("hostile_src", [Column], ["'; DROP TABLE victim; --"], ["it's \\ \"x\""]));

        await db.ApplyAsync(b => b.InsertSelect(
            Table, Cols(Column), SelectSource.From("hostile_src", "s").Select(Q("s", Column))));
        await db.ApplyAsync(b => b.InsertSelect(
            Table, Cols(Column), SelectSource.From("hostile_src", "s").Select(T("'; DROP TABLE victim; --\\")).Where(ColumnPredicate.Equal(Q("s", Column), T("it's \\ \"x\"")))));

        Assert.Equal(Sorted("'; DROP TABLE victim; --", "it's \\ \"x\"", "'; DROP TABLE victim; --\\"), await RowsAsync(db, Table, Column));
        Assert.Equal(0, await db.CountAsync("victim"));
    }
}
