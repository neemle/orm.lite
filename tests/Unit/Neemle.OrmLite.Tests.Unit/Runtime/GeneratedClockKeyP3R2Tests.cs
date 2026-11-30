// §803 FULL proposal (ORML-119/120/121, FULL pass 3, round 2); placed unchanged except mechanical fixes for QA execution.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class GeneratedClockKeyP3R2Tests
{
    private sealed class ClockIdentity
    {
        public long Id { get; set; }
        public string Note { get; set; } = "";
    }

    static GeneratedClockKeyP3R2Tests()
    {
        OrmMeta.Register<ClockIdentity>(
            EntityDescriptor.Of("ClockIdentity", "clock_identity", true)
                .Property("Id", "id", ColumnType.Int64, false, true)
                .Property("Note", "note", ColumnType.Text, false, false)
                .GeneratedKey());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_clock_assignment_to_the_generated_key_is_refused(
        bool sqlite, bool upsert)
    {
        ISqlProvider provider = sqlite
            ? global::Neemle.OrmLite.Sqlite.SqliteProvider.Instance
            : global::Neemle.OrmLite.Postgres.PostgresProvider.Instance;

        var store = new FakeDatabase();
        await using var source = store.Source();
        await using var db = new OrmContext(source, provider);
        var query = new Query<ClockIdentity>(db, _ => new ClockIdentity());
        var row = new Row<ClockIdentity>()
            .With(e => e.Note, "clock attack")
            .WithNow(e => e.Id);

        var error = Assert.Throws<ArgumentException>(() =>
        {
            if (upsert)
                _ = query.CompileUpsert(
                    row, [e => e.Id], OnConflict.DoNothing);
            else
                _ = query.CompileInsertMany([row]);
        });

        Assert.Equal(upsert ? "row" : "rows", error.ParamName);
        Assert.Contains("ClockIdentity", error.Message);
        Assert.Contains("\"id\"", error.Message);
        Assert.Empty(store.Executed);
    }
}
