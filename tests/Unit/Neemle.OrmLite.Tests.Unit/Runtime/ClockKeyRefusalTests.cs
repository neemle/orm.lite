using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-265 (fresh §803 pass 3 round 2 P3R2-F2): a Row's database-clock column (WithNow) is named by the row like a
/// value, so WithNow on the database-generated key is refused by the same ORML-252 refusal, with ArgumentException
/// before any SQL. WithNow on any other column of that entity is written as before.
/// </summary>
public sealed class ClockKeyRefusalTests
{
    private sealed class Stamped
    {
        public long Id { get; set; }

        public DateTime At { get; set; }
    }

    private const string Refusal = "\"id\" is the database-generated key of Stamped: the database produces this key, "
        + "so a row or an assignment may not name it. Leave it out and the database numbers the row.";

    static ClockKeyRefusalTests() =>
        OrmMeta.Register<Stamped>(EntityDescriptor.Of("Stamped", "unit_stamped", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("At", "at", ColumnType.Timestamp, false, false)
            .GeneratedKey());

    private static Query<Stamped> Query(FakeDatabase store) => new(store.Context(), _ => new Stamped());

    [Fact(DisplayName = "ORML-265 an InsertManyAsync or UpsertAsync row with WithNow on the generated key is refused before any SQL")]
    public async Task A_clock_on_the_key_is_refused()
    {
        var store = new FakeDatabase();

        var bulk = await Assert.ThrowsAsync<ArgumentException>(() => Query(store).InsertManyAsync([
            new Row<Stamped>().WithNow(s => s.At).WithNow(s => s.Id),
        ]));
        var upsert = await Assert.ThrowsAsync<ArgumentException>(() => Query(store).UpsertAsync(
            new Row<Stamped>().WithNow(s => s.Id), [s => s.Id], OnConflict.DoNothing));

        Assert.Equal(Refusal + " (Parameter 'rows')", bulk.Message);
        Assert.Equal(Refusal + " (Parameter 'row')", upsert.Message);
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "ORML-265 WithNow on another column of a generated-key entity is written, the key left to the database")]
    public async Task A_clock_on_another_column_is_written()
    {
        var store = new FakeDatabase();

        Assert.Equal(1, await Query(store).InsertManyAsync([new Row<Stamped>().WithNow(s => s.At)]));

        var executed = Assert.Single(store.Executed);
        Assert.Contains("\"at\"", executed.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"id\"", executed.Text, StringComparison.Ordinal);
    }
}
