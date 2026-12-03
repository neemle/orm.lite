using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.TableReads;

// ORML-291 I3 on a real engine: every refusal is made by name, no data statement runs for it (the data statement is the one
// statement event of the read; the catalogue reads are not events), nothing is returned and no table is changed. A hostile
// table name and a hostile text value are data or refused, and no table is dropped.
public sealed class TableReadRefusalTests
{
    private const string Hostile = "tr_rows\"; DROP TABLE tr_rows; --";

    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("tr_rows", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("name", ColumnType.Text))
            .InsertData("tr_rows", ["id", "name"], [1L, "ann"], [2L, "bob"]));
        await db.Scratch.ExecuteAsync("CREATE VIEW tr_view AS SELECT id, name FROM tr_rows");
        // The migration history and the row history exist, so a refusal of them is the library's rule and not an absent table.
        await db.Db.MigrateAsync();
        return db;
    }

    private static int Reads(DataOpDb db) => db.Sink.Statements.Count(s => s.Kind == StatementKind.Read);

    private static async Task<TException> RefusedAsync<TException>(DataOpDb db, string table, TableReadOptions? options = null)
        where TException : Exception
    {
        var before = Reads(db);
        var error = await Assert.ThrowsAsync<TException>(() => db.Db.ReadTableAsync(table, options));
        Assert.Equal(before, Reads(db));
        Assert.Equal(2, await db.CountAsync("tr_rows"));
        return error;
    }

    [SkippableTheory(DisplayName = "ORML-291 AC3 AC6 an absent table and a view are refused by name as UnknownTable with no data statement and nothing changed")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_absent_table_and_a_view_are_refused(string engine)
    {
        await using var db = await SeedAsync(engine);

        foreach (var name in new[] { "no_such_table", "tr_view" })
        {
            var error = await RefusedAsync<TableReadException>(db, name);
            Assert.Equal(TableReadError.UnknownTable, error.Error);
            Assert.Equal(name, error.Table);
            Assert.Contains(name, error.Message, StringComparison.Ordinal);
        }
    }

    [SkippableFact(DisplayName = "ORML-291 AC6 a materialized view on PostgreSQL is refused as UnknownTable")]
    public async Task A_materialized_view_is_refused()
    {
        await using var db = await SeedAsync("postgres");
        await db.Scratch.ExecuteAsync("CREATE MATERIALIZED VIEW tr_matview AS SELECT id, name FROM tr_rows");

        var error = await RefusedAsync<TableReadException>(db, "tr_matview");

        Assert.Equal(TableReadError.UnknownTable, error.Error);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC6 the library's own tables are refused by name before any connection: the migration history, the row history and, on SQLite, the marker table; sqlite_ objects are an argument error")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_library_tables_are_refused(string engine)
    {
        await using var db = await SeedAsync(engine);
        var names = new List<string> { "schema_migrations", "row_history" };
        if (engine == "sqlite") names.Add("orm_object_markers");

        foreach (var name in names)
        {
            var error = await RefusedAsync<LibraryOwnedObjectException>(db, name);
            Assert.Equal(name, error.Name);
            Assert.Equal(engine, error.Provider);
            Assert.Contains("whole-row read", error.Message, StringComparison.Ordinal);
        }
        if (engine == "sqlite")
        {
            Assert.Equal("table", (await RefusedAsync<LibraryOwnedObjectException>(db, "ORM_OBJECT_MARKERS")).Kind);
            var engineObject = await RefusedAsync<ArgumentException>(db, "sqlite_sequence");
            Assert.Equal("table", engineObject.ParamName);
            Assert.Equal("table", (await RefusedAsync<ArgumentException>(db, "SQLITE_MASTER")).ParamName);
        }
    }

    [SkippableTheory(DisplayName = "ORML-291 AC3 AC9 an unknown column of the predicate or of the order is refused by name before the data statement")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_unknown_column_is_refused(string engine)
    {
        await using var db = await SeedAsync(engine);

        var where = await RefusedAsync<TableReadException>(db, "tr_rows",
            new TableReadOptions { Where = ColumnPredicate.Or(ColumnPredicate.Equal(C("id"), I(1)), ColumnPredicate.Equal(C("ghost"), T("x"))) });
        Assert.Equal(TableReadError.UnknownColumn, where.Error);
        Assert.Equal("ghost", where.Column);

        var order = await RefusedAsync<TableReadException>(db, "tr_rows", new TableReadOptions { OrderBy = [new TableOrder("id"), new TableOrder("phantom")] });
        Assert.Equal(TableReadError.UnknownColumn, order.Error);
        Assert.Equal("phantom", order.Column);
        Assert.Equal("tr_rows", order.Table);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC8 a table with a column of a type the map does not hold is refused by that column's name, even when the read names only other columns")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_unmapped_native_type_is_refused_by_column(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.Scratch.ExecuteAsync(engine == "sqlite" ? "ALTER TABLE tr_rows ADD COLUMN amount numeric" : "ALTER TABLE tr_rows ADD COLUMN amount integer[]");

        var error = await RefusedAsync<TableReadException>(db, "tr_rows", new TableReadOptions { Where = ColumnPredicate.Equal(C("id"), I(1)) });

        Assert.Equal(TableReadError.UnsupportedColumnType, error.Error);
        Assert.Equal("amount", error.Column);
        Assert.Contains("amount", error.Message, StringComparison.Ordinal);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC5 a hostile table name is refused by name (one quoted identifier that is no table) and a hostile text value is data: no table is dropped and no row matches")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Hostile_text_is_data_or_refused(string engine)
    {
        await using var db = await SeedAsync(engine);

        var name = await RefusedAsync<TableReadException>(db, Hostile);
        Assert.Equal(TableReadError.UnknownTable, name.Error);
        // A semicolon is part of one quoted name that no table has; a dot, a blank and a NUL are refused as arguments.
        Assert.Equal(TableReadError.UnknownTable, (await RefusedAsync<TableReadException>(db, "tr_rows;")).Error);
        foreach (var bad in new[] { "tr.rows", "", " ", "tr\0rows" })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => db.Db.ReadTableAsync(bad));

        var read = await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { Where = ColumnPredicate.Equal(C("name"), T("'; DROP TABLE tr_rows; --")) });

        Assert.Empty(read.Rows);
        Assert.Equal(2, await db.CountAsync("tr_rows"));
    }
}
