// §803 FULL proposal (ORML-119/120/121/127, FULL pass 2, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class GraphWriteShapeFreshAttackTests
{
    private sealed class GeneratedMarker { }
    private sealed class VersionedMarker { }

    private sealed class Row<TMarker>
    {
        public long Id { get; set; }
        public long Version { get; set; }
        public string Note { get; set; } = "";
    }

    [Fact]
    public Task Public_binding_cannot_enable_generated_key_graph_save() =>
        Check<GeneratedMarker>(generated: true);

    [Fact]
    public Task Public_binding_cannot_enable_versioned_graph_save() =>
        Check<VersionedMarker>(generated: false);

    private static async Task Check<TMarker>(bool generated)
    {
        var store = new FakeDatabase();
        await using var db = store.Context();

        var descriptor = EntityDescriptor.Of(
                typeof(Row<TMarker>).FullName!,
                generated ? "review_graph_generated" : "review_graph_versioned",
                true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Version", "version", ColumnType.Int64, false, false)
            .Property("Note", "note", ColumnType.Text, false, false);

        if (generated)
            descriptor.GeneratedKey();
        else
            descriptor.RowVersion("Version");

        var error = await Assert.ThrowsAsync<GraphSaveException>(async () =>
        {
            OrmMeta.Register<Row<TMarker>>(descriptor);

            GraphSaveModel.Register(
                new GraphSaveEntityBinding<Row<TMarker>, long>(
                    descriptor,
                    static row => [row.Id, row.Version, row.Note],
                    static row => row.Id,
                    static _ => new Row<TMarker>(),
                    []));

            var plan = new GraphSavePlan(
                GraphSaveIntents.Empty,
                GraphSavePermissions.None,
                new GraphSaveLimits(
                    new GraphSaveTraversalLimits(1, 1, 1),
                    new GraphSaveWorkLimits(1, 1, 1)));

            await GraphSave.SaveAsync(
                db,
                new GraphSaveRequest<Row<TMarker>>(
                    new Row<TMarker>
                    {
                        Id = generated ? 0 : 1,
                        Version = 1,
                        Note = "stale"
                    },
                    generated ? GraphSaveIntent.Insert : GraphSaveIntent.Update,
                    plan));
        });

        Assert.Equal(GraphSaveError.UnsupportedMapping, error.Error);
        Assert.Equal(GraphSaveOutcome.NotStarted, error.Outcome);
        Assert.Empty(store.Executed);
    }
}
