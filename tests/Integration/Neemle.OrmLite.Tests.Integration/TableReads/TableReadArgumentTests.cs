using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;

namespace Neemle.OrmLite.Tests.Integration.TableReads;

// ORML-291 I3 again on this tier (each tier covers the changed lines alone): every defect of an argument is refused as an
// argument before any command, on both members of a context and of a unit, with no statement event and nothing changed, on
// real SQLite and PostgreSQL. A provider written outside the library has no port and is refused by name.
public sealed class TableReadArgumentTests
{
    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("tr_args", t => t.Column("id", ColumnType.Int64, false, true).Column("name", ColumnType.Text))
            .InsertData("tr_args", ["id", "name"], [1L, "ann"]));
        return db;
    }

    private sealed class PlainProvider : ISqlProvider
    {
        public string Id => "plain";

        public CapabilitySet Capabilities => TestCapabilities.All(Support.Native);

        public ISerializer CreateSerializer() => Sqlite.SqliteProvider.Instance.CreateSerializer();
    }

    private static async Task<Exception> RefusedAsync(DataOpDb db, string? table, TableReadOptions? options = null)
    {
        var before = db.Sink.Statements.Count;

        var buffered = await Record.ExceptionAsync(() => db.Db.ReadTableAsync(table!, options));
        var streamed = Record.Exception(() => { _ = db.Db.StreamTableAsync(table!, options); });
        await using var unit = await UnitOfWork.BeginAsync(db.Db);
        var inUnit = await Record.ExceptionAsync(() => unit.ReadTableAsync(table!, options));
        var streamedInUnit = Record.Exception(() => { _ = unit.StreamTableAsync(table!, options); });

        Assert.NotNull(buffered);
        foreach (var other in new[] { streamed, inUnit, streamedInUnit })
            Assert.Equal(buffered.GetType(), other?.GetType());
        Assert.Equal(before, db.Sink.Statements.Count);
        return buffered;
    }

    [SkippableTheory(DisplayName = "ORML-291 AC5 a null, empty, blank, NUL, lone surrogate and dotted table name is refused as an argument named table, on both members, a context and a unit")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_name_no_table_can_have(string engine)
    {
        await using var db = await SeedAsync(engine);

        Assert.Equal("table", Assert.IsType<ArgumentNullException>(await RefusedAsync(db, null)).ParamName);
        foreach (var name in new[] { "", "  ", "a\0b", "ab\uD800cd", "main.tr_args" })
            Assert.Equal("table", Assert.IsType<ArgumentException>(await RefusedAsync(db, name)).ParamName);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC5 a 64-byte name is refused on PostgreSQL, which keeps 63 bytes, and is an absent table on SQLite, which keeps no limit")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_identifier_limit(string engine)
    {
        await using var db = await SeedAsync(engine);
        var name = new string('x', 64);

        if (engine == "postgres") Assert.Equal("table", Assert.IsType<ArgumentException>(await RefusedAsync(db, name)).ParamName);
        else Assert.Equal(TableReadError.UnknownTable, (await Assert.ThrowsAsync<TableReadException>(() => db.Db.ReadTableAsync(name))).Error);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC6 sqlite_ objects are an argument error on SQLite, and the library tables are refused before any connection in the spelling each provider compares")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Engine_and_library_names(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.Db.MigrateAsync();

        foreach (var name in engine == "sqlite" ? new[] { "sqlite_master", "SQLITE_SEQUENCE" } : [])
            Assert.Equal("table", Assert.IsType<ArgumentException>(await RefusedAsync(db, name)).ParamName);
        foreach (var name in engine == "sqlite" ? new[] { "schema_migrations", "ROW_HISTORY", "Orm_Object_Markers" } : ["schema_migrations", "row_history"])
            Assert.Equal(name, Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(db, name)).Name);
        if (engine == "postgres")
            Assert.Equal(TableReadError.UnknownTable, (await Assert.ThrowsAsync<TableReadException>(() => db.Db.ReadTableAsync("SCHEMA_MIGRATIONS"))).Error);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC10 a negative Limit or Offset, an order that names no column or a defective one and a predicate through a source alias are refused as options")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Options(string engine)
    {
        await using var db = await SeedAsync(engine);

        Assert.Equal("options", Assert.IsType<ArgumentOutOfRangeException>(await RefusedAsync(db, "tr_args", new TableReadOptions { Limit = -1 })).ParamName);
        Assert.Equal("options", Assert.IsType<ArgumentOutOfRangeException>(await RefusedAsync(db, "tr_args", new TableReadOptions { Offset = -1 })).ParamName);
        foreach (var column in new[] { null, "", " ", "a\0", "ab\uD800" })
            Assert.Equal("options", Assert.IsType<ArgumentException>(await RefusedAsync(db, "tr_args", new TableReadOptions { OrderBy = [new TableOrder("id"), new TableOrder(column!)] })).ParamName);
        var aliased = new TableReadOptions { Where = ColumnPredicate.Equal(ColumnValue.Column("s", "id"), ColumnValue.Integer(1)) };
        Assert.Equal("options", Assert.IsType<ArgumentException>(await RefusedAsync(db, "tr_args", aliased)).ParamName);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC1 a provider written outside the library has no table-read port and is refused by name on a real data source")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_provider_with_no_port(string engine)
    {
        await using var db = await SeedAsync(engine);
        await using var context = new OrmContext(db.Db.DataSource, new PlainProvider());

        var buffered = await Assert.ThrowsAsync<NotSupportedException>(() => context.ReadTableAsync("tr_args"));
        var streamed = Assert.Throws<NotSupportedException>(() => context.StreamTableAsync("tr_args"));

        Assert.Contains("'plain'", buffered.Message, StringComparison.Ordinal);
        Assert.Equal(buffered.Message, streamed.Message);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC1 a committed unit refuses both members and a disposed unit raises ObjectDisposedException")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_finished_unit(string engine)
    {
        await using var db = await SeedAsync(engine);
        var unit = await UnitOfWork.BeginAsync(db.Db);
        await unit.CommitAsync();

        Assert.IsType<InvalidOperationException>(Record.Exception(() => { _ = unit.ReadTableAsync("tr_args"); }));
        Assert.IsType<InvalidOperationException>(Record.Exception(() => { _ = unit.StreamTableAsync("tr_args"); }));
        await unit.DisposeAsync();
        Assert.IsType<ObjectDisposedException>(Record.Exception(() => { _ = unit.ReadTableAsync("tr_args"); }));
        Assert.IsType<ObjectDisposedException>(Record.Exception(() => { _ = unit.StreamTableAsync("tr_args"); }));
    }
}
