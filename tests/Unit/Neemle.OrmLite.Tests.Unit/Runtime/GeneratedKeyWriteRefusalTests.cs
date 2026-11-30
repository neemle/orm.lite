using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-252: the database produces the key of a [DatabaseGenerated] entity, so a bulk insert or upsert row that names
/// it, and an assignment to it, are refused with ArgumentException before any SQL. A row that leaves the key out, an
/// entity whose key is not generated, and a type registered without a descriptor are written as before.
/// </summary>
public sealed class GeneratedKeyWriteRefusalTests
{
    private sealed class Generated
    {
        public long Id { get; set; }

        public string Note { get; set; } = "";
    }

    private sealed class Plain
    {
        public long Id { get; set; }

        public string Note { get; set; } = "";
    }

    private sealed class Hand
    {
        public long Id { get; set; }

        public string Note { get; set; } = "";
    }

    private const string Refusal = "\"id\" is the database-generated key of Generated: the database produces this key, "
        + "so a row or an assignment may not name it. Leave it out and the database numbers the row.";

    static GeneratedKeyWriteRefusalTests()
    {
        OrmMeta.Register<Generated>(EntityDescriptor.Of("Generated", "unit_generated", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, false, false)
            .GeneratedKey());
        OrmMeta.Register<Plain>(EntityDescriptor.Of("Plain", "unit_plain", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, false, false));
        OrmMeta.Register<Hand>("unit_hand", p => p == "Id" ? "id" : "note", ["id", "note"]);
    }

    private static Query<T> Query<T>(FakeDatabase store) => new(store.Context(), _ => default!);

    private static async Task<ArgumentException> Refused(FakeDatabase store, Func<Task> write)
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(write);
        Assert.Empty(store.Executed);
        return error;
    }

    [Fact(DisplayName = "ORML-252 an InsertManyAsync row that names the generated key is refused before any SQL")]
    public async Task A_bulk_row_naming_the_key_is_refused()
    {
        var store = new FakeDatabase();

        var error = await Refused(store, () => Query<Generated>(store).InsertManyAsync([
            new Row<Generated>().With(g => g.Note, "a"),
            new Row<Generated>().With(g => g.Id, 7L).With(g => g.Note, "b"),
        ]));

        Assert.Equal(Refusal + " (Parameter 'rows')", error.Message);
        Assert.Equal("rows", error.ParamName);
    }

    [Fact(DisplayName = "ORML-252 an UpsertAsync insert row that names the generated key is refused before any SQL")]
    public async Task An_upsert_row_naming_the_key_is_refused()
    {
        var store = new FakeDatabase();

        var error = await Refused(store, () => Query<Generated>(store).UpsertAsync(
            new Row<Generated>().With(g => g.Id, 7L).With(g => g.Note, "a"), [g => g.Id], OnConflict.DoNothing));

        Assert.Equal("row", error.ParamName);
    }

    [Fact(DisplayName = "ORML-252 an UpsertAsync assignment to the generated key is refused before any SQL")]
    public async Task An_upsert_assignment_to_the_key_is_refused()
    {
        var store = new FakeDatabase();

        var error = await Refused(store, () => Query<Generated>(store).UpsertAsync(
            new Row<Generated>().With(g => g.Note, "a"), [g => g.Note], OnConflict.DoUpdate,
            [UpsertSet<Generated>.Inserted(g => g.Note), UpsertSet<Generated>.Increment(g => g.Id, 1)]));

        Assert.Equal("sets", error.ParamName);
    }

    [Theory(DisplayName = "ORML-252 a Set of the generated key is refused before any SQL, whichever Set form assigns it")]
    [InlineData("Set")]
    [InlineData("SetIncrement")]
    [InlineData("SetColumn")]
    public async Task A_set_of_the_key_is_refused(string form)
    {
        var store = new FakeDatabase();

        var error = await Refused(store, () =>
        {
            var query = Query<Generated>(store).Where(g => g.Note == "a");
            _ = form switch
            {
                "Set" => query.Set(g => g.Id, 7L),
                "SetIncrement" => query.SetIncrement(g => g.Id, 1),
                _ => query.SetColumn(g => g.Id, g => g.Id),
            };
            return query.UpdateAsync();
        });

        Assert.Equal(Refusal + " (Parameter 'column')", error.Message);
    }

    [Fact(DisplayName = "ORML-252 rows and assignments that leave the generated key out are written, the database numbering the rows")]
    public async Task Writes_without_the_key_run()
    {
        var store = new FakeDatabase().Answer(2).Answer(1).Answer(1);

        Assert.Equal(2, await Query<Generated>(store).InsertManyAsync([
            new Row<Generated>().With(g => g.Note, "a"),
            new Row<Generated>().With(g => g.Note, "b"),
        ]));
        await Query<Generated>(store).UpsertAsync(new Row<Generated>().With(g => g.Note, "c"), [g => g.Note],
            OnConflict.DoUpdate, [UpsertSet<Generated>.Inserted(g => g.Note)]);
        Assert.Equal(1, await Query<Generated>(store).Where(g => g.Id == 1L).Set(g => g.Note, "d").UpdateAsync());

        Assert.Equal(3, store.Executed.Count);
        Assert.DoesNotContain("\"id\"", store.Executed[0].Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-252 an entity whose key is not generated, and a type registered without a descriptor, still write the key they are given")]
    public async Task Other_keys_are_written_as_given()
    {
        var store = new FakeDatabase().Answer(1).Answer(1);

        Assert.Equal(1, await Query<Plain>(store).InsertManyAsync([new Row<Plain>().With(p => p.Id, 7L).With(p => p.Note, "a")]));
        Assert.Equal(1, await Query<Hand>(store).InsertManyAsync([new Row<Hand>().With(h => h.Id, 8L).With(h => h.Note, "b")]));

        Assert.Equal([7L, 8L], store.Executed.Select(e => e.Values.Values.OfType<long>().Single()));
    }
}
