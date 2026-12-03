using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>
/// ORML-291 U1 (AC5, AC9, AC10, AC14): every defect of an argument is refused before any command runs, on both providers, on
/// both members and in both places (a context, which opens no connection, and a unit of work, which has its own and runs
/// nothing). The exception type and the parameter name are the contract; the data statement never exists.
/// </summary>
public sealed class TableReadArgumentTests
{
    // SQLite begins a transaction on its own connection class, which a double is not, so a unit of work over a double is
    // PostgreSQL's alone; the unit form on SQLite is the Integration tier's (the unit form is the same code on both).
    public static TheoryData<string, string> Places => new()
    {
        { "sqlite", "context" }, { "postgres", "context" }, { "postgres", "unit" },
    };

    private static string Lone => "ab\uD800cd";

    // Runs the call on the buffered member and on the stream member and checks that neither ran a command or opened a connection.
    private static async Task<Exception> RefusedAsync(string engine, string where, string table, TableReadOptions? options = null)
    {
        await using var open = await OpenTable.OpenAsync(engine, where);
        var commands = open.Store.Commands.Count;
        var opened = open.Store.Opened;

        var buffered = await Record.ExceptionAsync(() => open.Target.ReadTableAsync(table, options));
        var streamed = Record.Exception(() => open.Target.StreamTableAsync(table, options));

        Assert.NotNull(buffered);
        Assert.NotNull(streamed);
        Assert.Equal(buffered.GetType(), streamed.GetType());
        Assert.Equal(commands, open.Store.Commands.Count);
        Assert.Equal(opened, open.Store.Opened);
        return buffered;
    }

    [Theory(DisplayName = "ORML-291 AC5 a null table is an ArgumentNullException named table")]
    [MemberData(nameof(Places))]
    public async Task A_null_table(string engine, string where)
    {
        var error = await RefusedAsync(engine, where, null!);

        Assert.Equal("table", Assert.IsType<ArgumentNullException>(error).ParamName);
    }

    [Theory(DisplayName = "ORML-291 AC5 an empty, blank, NUL, lone surrogate and dotted table name is an ArgumentException named table that names the cause")]
    [MemberData(nameof(Places))]
    public async Task A_name_no_table_can_have(string engine, string where)
    {
        foreach (var (name, cause) in new[]
        {
            ("", "empty or blank"), ("   ", "empty or blank"), ("a\0b", "NUL"), (Lone, "surrogate"), ("main.items", "dot"),
        })
        {
            var error = await RefusedAsync(engine, where, name);

            var argument = Assert.IsType<ArgumentException>(error);
            Assert.Equal("table", argument.ParamName);
            Assert.Contains(cause, argument.Message, StringComparison.Ordinal);
        }
    }

    [Theory(DisplayName = "ORML-291 AC5 a name over the provider's identifier limit is refused where the provider keeps a limit, and passes the argument checks where it keeps none")]
    [MemberData(nameof(Places))]
    public async Task The_identifier_limit(string engine, string where)
    {
        var name = new string('x', 64);
        if (engine == "postgres")
        {
            var error = await RefusedAsync(engine, where, name);
            Assert.Equal("table", Assert.IsType<ArgumentException>(error).ParamName);
            Assert.Contains("64 bytes", error.Message, StringComparison.Ordinal);
            Assert.Equal("table", Assert.IsType<ArgumentException>(await RefusedAsync(engine, where, new string('é', 32))).ParamName);
            return;
        }
        await using var open = await OpenTable.OpenAsync(engine, where, TableScripts.Sqlite(name, [new ScriptColumn("id", "integer")], exists: false));
        var unknown = await Assert.ThrowsAsync<TableReadException>(() => open.Target.ReadTableAsync(name));
        Assert.Equal(TableReadError.UnknownTable, unknown.Error);
    }

    [Theory(DisplayName = "ORML-291 AC6 sqlite_ names in any casing are an ArgumentException on SQLite and an ordinary name on PostgreSQL")]
    [MemberData(nameof(Places))]
    public async Task Engine_names(string engine, string where)
    {
        foreach (var name in new[] { "sqlite_sequence", "SQLITE_MASTER", "Sqlite_Stat1" })
        {
            if (engine == "sqlite")
            {
                var error = await RefusedAsync(engine, where, name);
                Assert.Equal("table", Assert.IsType<ArgumentException>(error).ParamName);
                Assert.Contains(name, error.Message, StringComparison.Ordinal);
            }
            else
            {
                await using var open = await OpenTable.OpenAsync(engine, where, TableScripts.Postgres([new ScriptColumn("id", "integer")], exists: false));
                Assert.Equal(TableReadError.UnknownTable, (await Assert.ThrowsAsync<TableReadException>(() => open.Target.ReadTableAsync(name))).Error);
            }
        }
    }

    [Theory(DisplayName = "ORML-291 AC6 the library's own tables are a LibraryOwnedObjectException naming the table, exactly spelled on both providers and in any ASCII case on SQLite, and the marker table is the library's on SQLite alone")]
    [MemberData(nameof(Places))]
    public async Task Library_tables(string engine, string where)
    {
        var owned = new List<string> { "schema_migrations", "row_history" };
        if (engine == "sqlite") owned.AddRange(["orm_object_markers", "SCHEMA_MIGRATIONS", "Row_History", "ORM_Object_Markers"]);
        foreach (var name in owned)
        {
            var error = Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(engine, where, name));
            Assert.Equal(name, error.Name);
            Assert.Equal("table", error.Kind);
            Assert.Equal(engine, error.Provider);
            Assert.Contains("whole-row read", error.Message, StringComparison.Ordinal);
        }
        if (engine == "postgres")
            foreach (var name in new[] { "orm_object_markers", "SCHEMA_MIGRATIONS" })
            {
                await using var open = await OpenTable.OpenAsync(engine, where, TableScripts.Postgres([new ScriptColumn("id", "integer")], exists: false));
                Assert.Equal(TableReadError.UnknownTable, (await Assert.ThrowsAsync<TableReadException>(() => open.Target.ReadTableAsync(name))).Error);
            }
    }

    [Theory(DisplayName = "ORML-291 AC10 a negative Limit or Offset, and an order that names no column or a defective one, are refused as options")]
    [MemberData(nameof(Places))]
    public async Task Options(string engine, string where)
    {
        Assert.Equal("options", Assert.IsType<ArgumentOutOfRangeException>(await RefusedAsync(engine, where, "items", new TableReadOptions { Limit = -1 })).ParamName);
        Assert.Equal("options", Assert.IsType<ArgumentOutOfRangeException>(await RefusedAsync(engine, where, "items", new TableReadOptions { Offset = -1 })).ParamName);
        foreach (var (column, cause) in new[] { (null, "no column"), ("", "no column"), (" ", "no column"), ("a\0", "NUL"), (Lone, "surrogate") })
        {
            var error = Assert.IsType<ArgumentException>(await RefusedAsync(engine, where, "items", new TableReadOptions { OrderBy = [new TableOrder("id"), new TableOrder(column!)] }));
            Assert.Equal("options", error.ParamName);
            Assert.Contains("OrderBy[1]", error.Message, StringComparison.Ordinal);
            Assert.Contains(cause, error.Message, StringComparison.Ordinal);
        }
        var aliased = Assert.IsType<ArgumentException>(await RefusedAsync(engine, where, "items",
            new TableReadOptions { Where = ColumnPredicate.Equal(ColumnValue.Column("s", "id"), ColumnValue.Integer(1)) }));
        Assert.Equal("options", aliased.ParamName);
        Assert.Contains("alias", aliased.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-291 AC1 a provider written outside the library has no table-read port and is refused by name before any command")]
    public async Task A_provider_with_no_port()
    {
        var store = new TableDatabase();
        await using var context = new OrmContext(store.Source(), new NoDiffProvider());

        var buffered = await Assert.ThrowsAsync<NotSupportedException>(() => context.ReadTableAsync("items"));
        var streamed = Assert.Throws<NotSupportedException>(() => context.StreamTableAsync("items"));

        Assert.Contains("'plain'", buffered.Message, StringComparison.Ordinal);
        Assert.Equal(buffered.Message, streamed.Message);
        Assert.Equal(0, store.Opened);
        Assert.Empty(store.Commands);
    }

    [Fact(DisplayName = "ORML-291 AC1 a committed unit refuses both members and a disposed unit raises ObjectDisposedException")]
    public async Task A_finished_unit()
    {
        var store = new TableDatabase();
        await using var context = store.Context(TableScripts.Provider("postgres"));
        var unit = await UnitOfWork.BeginAsync(context);
        await unit.CommitAsync();

        Assert.IsType<InvalidOperationException>(Record.Exception(() => { _ = unit.ReadTableAsync("items"); }));
        Assert.IsType<InvalidOperationException>(Record.Exception(() => { _ = unit.StreamTableAsync("items"); }));

        await unit.DisposeAsync();
        Assert.IsType<ObjectDisposedException>(Record.Exception(() => { _ = unit.ReadTableAsync("items"); }));
        Assert.IsType<ObjectDisposedException>(Record.Exception(() => { _ = unit.StreamTableAsync("items"); }));
    }
}
