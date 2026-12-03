using System.Globalization;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;

namespace Neemle.OrmLite.Tests.Integration.InsertFromSelect;

// ORML-285 on a real engine: the shared helpers of the InsertSelect scenarios. A database is the one of ORML-284's kit (a fresh
// SQLite file or a new PostgreSQL database; a PostgreSQL test skips without ORMLITE_TEST_POSTGRES). The tables are made and
// filled by the migration runner; what a test expects is written in the test as plain values, never derived from the op, and what
// it reads back is read through the typed statement executor (a Select over ColumnRef), never through the op under test.
internal static class Sel
{
    public static ColumnValue Q(string alias, string column) => ColumnValue.Column(alias, column);

    public static ColumnValue T(string text) => ColumnValue.Text(text);

    public static ColumnValue I(long number) => ColumnValue.Integer(number);

    public static ColumnPredicate Eq(ColumnValue left, ColumnValue right) => ColumnPredicate.Equal(left, right);

    public static IReadOnlyList<string> Cols(params string[] columns) => columns;

    // The four-table-column world of the row scenarios: a source of people, a table of their tags, and an empty target that has
    // no key, so duplicates and NULLs stay visible.
    public static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("sel_src", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("name", ColumnType.Text)
                .Column("kind", ColumnType.Text)
                .Column("rank", ColumnType.Int32))
            .CreateTable("sel_oth", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("src_id", ColumnType.Int64)
                .Column("tag", ColumnType.Text))
            .CreateTable("sel_tgt", t => t
                .Column("id", ColumnType.Int64)
                .Column("label", ColumnType.Text)
                .Column("n", ColumnType.Int32))
            .InsertData("sel_src", ["id", "name", "kind", "rank"],
                [1L, "Ann", "x", 5],
                [2L, "bob", "y", 15],
                [3L, null, "x", 7],
                [4L, "Dan", "z", null],
                [5L, "ann", "x", 20])
            .InsertData("sel_oth", ["id", "src_id", "tag"],
                [10L, 1L, "t1"],
                [11L, 1L, "t1b"],
                [12L, 2L, "t2"],
                [13L, 99L, "orphan"]));
        return db;
    }

    // Every row of a table as one text per row over the named columns (a NULL is "~"), sorted ordinally so that no engine's
    // ordering of NULLs or of text matters: two lists equal means the table holds exactly those rows, duplicates included.
    public static async Task<List<string>> RowsAsync(DataOpDb db, string table, params string[] columns)
    {
        var select = new Select([.. columns.Select(c => (Node)new ColumnRef(c))], new TableRef(table));
        var rows = await db.Db.RowsAsync(select, r =>
        {
            var parts = new string[r.FieldCount];
            for (var i = 0; i < parts.Length; i++)
                parts[i] = r.IsDBNull(i) ? "~" : Text(r.GetValue(i));
            return string.Join("|", parts);
        });
        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    public static string Text(object value) => value switch
    {
        bool b => b ? "true" : "false",
        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "?",
    };

    public static List<string> Sorted(params string[] rows) => [.. rows.Order(StringComparer.Ordinal)];

    // The inserted rows the engine reported for the one InsertSelect run since `seen` statements: the statement events of the
    // migration unit are Ddl events whose text starts with INSERT INTO.
    public static List<StatementEvent> Inserts(DataOpDb db, string table) => db.Sink.Statements
        .Where(s => s.Kind == StatementKind.Ddl && s.Text.StartsWith("INSERT INTO \"" + table + "\" ", StringComparison.Ordinal) && s.Text.Contains(" SELECT ", StringComparison.Ordinal))
        .ToList();
}
