using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner.Catalogue;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class RenameAndSequencePlanTests
{
    private const string Docs = "s2_docs";

    [Fact(DisplayName = "a rename of a table the catalogue does not list plans the rename alone")]
    public async Task A_rename_of_an_unlisted_table_plans_the_rename()
    {
        var database = new ScriptedSqlite().Read(Schema).Read(Columns(Docs));

        var plan = await Planning.PlanAsync(database, new RenameTable(Docs, "s2_new"));

        Assert.Equal(["ALTER TABLE \"s2_docs\" RENAME TO \"s2_new\""], plan);
    }

    // The new name "s2x.y" could read as column "y..." of a table "s2x", but no marker is held under the new key.
    [Fact(DisplayName = "a marker moves to a name that only could be read as another table's, when none is held there")]
    public async Task A_marker_moves_to_an_unheld_dotted_key()
    {
        const string Old = "column:s2_docs.deleted_at";
        const string New = "column:s2x.y.deleted_at";
        object?[][] schema =
        [
            Table(Docs, "CREATE TABLE s2_docs (deleted_at)"),
            IndexObject("ix_deleted", Docs, "CREATE INDEX ix_deleted ON s2_docs (deleted_at)"),
            Table("s2x", "CREATE TABLE s2x (id)"),
            MarkerTable(),
        ];
        var database = new ScriptedSqlite()
            .Read(Schema, schema)
            .Read(Columns(Docs), Column("deleted_at"))
            .Read(Marker(Old), ["0100"])
            .Read(Marker(New));

        var plan = await Planning.PlanAsync(database, new RenameTable(Docs, "s2x.y"));

        Assert.Equal(["ALTER TABLE \"s2_docs\" RENAME TO \"s2x.y\"", Forget(Old), .. Remember(New, "0100")], plan);
    }

    private const string SequenceDdl =
        "CREATE TABLE IF NOT EXISTS \"orm_sequences\" (\"name\" text NOT NULL PRIMARY KEY, \"start\" integer NOT NULL, "
        + "\"increment\" integer NOT NULL, \"last\" integer, \"created_by\" text NOT NULL)";

    private const string Held = "SELECT \"name\" FROM \"orm_sequences\" WHERE \"name\" = 's2_seq'";

    private const string Forgotten = "DELETE FROM \"orm_sequences\" WHERE \"name\" = 's2_seq'";

    private static readonly string[] SequenceColumns = ["name", "start", "increment", "last", "created_by"];

    // The stored definition names the columns that table_xinfo then lists.
    private static ScriptedSqlite WithSequenceTable(params string[] columns) => new ScriptedSqlite()
        .Read(Schema, Table("orm_sequences", $"CREATE TABLE orm_sequences ({string.Join(", ", columns)})"))
        .Read(Columns("orm_sequences"), columns.Select(c => Column(c)).ToArray());

    [Theory(DisplayName = "a sequence is created in the library's table and carries the version that created it")]
    [InlineData(null, "")]
    [InlineData("0100", "0100")]
    public async Task A_sequence_is_created(string? version, string owner)
    {
        var database = new ScriptedSqlite().Read(Schema);

        var plan = await Planning.PlanAsync(database, new CreateSequence("s2_seq", 5, 2), version);

        Assert.Equal(
            [
                SequenceDdl,
                "INSERT INTO \"orm_sequences\" (\"name\", \"start\", \"increment\", \"last\", \"created_by\") "
                + $"VALUES ('s2_seq', 5, 2, NULL, '{owner}')",
            ],
            plan);
    }

    [Fact(DisplayName = "a guarded create of a sequence that is held plans nothing")]
    public async Task A_held_sequence_is_left()
    {
        var database = WithSequenceTable(SequenceColumns).Read(Held, ["s2_seq"]);

        Assert.Empty(await Planning.PlanAsync(database, new CreateSequence("s2_seq")));
    }

    [Fact(DisplayName = "a plain create of a sequence that is held is refused")]
    public async Task A_held_sequence_refuses_a_plain_create()
    {
        var database = WithSequenceTable(SequenceColumns).Read(Held, ["s2_seq"]);

        var refusal = await Planning.RefusedAsync<InvalidOperationException>(
            database, new CreateSequence("s2_seq", IfNotExists: false));

        Assert.Equal("sequence 's2_seq' already exists. Nothing was executed.", refusal.Message);
    }

    [Fact(DisplayName = "a table of the sequence table's name with other columns is refused")]
    public async Task A_foreign_sequence_table_is_refused()
    {
        var database = WithSequenceTable("name", "value");

        var refusal = await Planning.RefusedAsync<InvalidOperationException>(database, new DropSequence("s2_seq"));

        Assert.Equal(
            "table 'orm_sequences' exists and its columns are not those of the library's sequence table; "
            + "rename that table. Nothing was executed.",
            refusal.Message);
    }

    [Fact(DisplayName = "a held sequence is dropped by forgetting its row")]
    public async Task A_held_sequence_is_dropped()
    {
        var database = WithSequenceTable("NAME", "START", "INCREMENT", "LAST", "CREATED_BY").Read(Held, ["s2_seq"]);

        Assert.Equal([Forgotten], await Planning.PlanAsync(database, new DropSequence("s2_seq")));
    }

    [Theory(DisplayName = "a guarded drop of a sequence that is not held plans nothing, with the table or without it")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_guarded_drop_of_an_absent_sequence_plans_nothing(bool table)
    {
        var database = table ? WithSequenceTable(SequenceColumns).Read(Held) : new ScriptedSqlite().Read(Schema);

        Assert.Empty(await Planning.PlanAsync(database, new DropSequence("s2_seq")));
    }

    [Fact(DisplayName = "a plain drop of a sequence that is not held is refused")]
    public async Task A_plain_drop_of_an_absent_sequence_is_refused()
    {
        var database = new ScriptedSqlite().Read(Schema);

        await Planning.RefusedAsync<UnknownSequenceException>(database, new DropSequence("s2_seq", IfExists: false));
    }

    [Theory(DisplayName = "the inverse of a guarded create forgets only the row its own version wrote")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_drop_of_what_this_version_created(bool table)
    {
        var database = table ? WithSequenceTable(SequenceColumns) : new ScriptedSqlite().Read(Schema);

        var plan = await Planning.PlanAsync(database, new DropSequence("s2_seq") { OnlyIfCreated = true }, "0100");

        string[] expected = table
            ? ["DELETE FROM \"orm_sequences\" WHERE (\"name\" = 's2_seq' AND \"created_by\" = '0100')"]
            : [];
        Assert.Equal(expected, plan);
    }
}
