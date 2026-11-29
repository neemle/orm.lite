using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-120/121 (fresh pass round 1, R1-F1/R1-F2): a graph save and an orphan replacement write the keys they are given
/// and check no version, so a binding supplied through the public API for an entity with a database-generated key or a
/// row version is refused, and so is a binding whose registered descriptor declares either one afterwards.
/// </summary>
public sealed class WriteModelBindingTests
{
    public sealed class Row<TMarker>
    {
        public long Id { get; set; }

        public long Version { get; set; }

        public string Note { get; set; } = "";
    }

    public sealed class GraphGenerated;
    public sealed class GraphVersioned;
    public sealed class GraphLate;
    public sealed class OrphanGenerated;
    public sealed class OrphanVersioned;
    public sealed class OrphanLate;

    private static EntityDescriptor Descriptor<TMarker>(string? flag)
    {
        var descriptor = EntityDescriptor.Of(typeof(Row<TMarker>).FullName!, "unit_" + typeof(TMarker).Name.ToLowerInvariant(), true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Version", "version", ColumnType.Int64, false, false)
            .Property("Note", "note", ColumnType.Text, false, false);
        if (flag == "generated") descriptor.GeneratedKey();
        if (flag == "version") descriptor.RowVersion("Version");
        return descriptor;
    }

    private static GraphSaveEntityBinding<Row<T>, long> Graph<T>(EntityDescriptor descriptor) =>
        new(descriptor, static row => [row.Id, row.Version, row.Note], static row => row.Id, static _ => new Row<T>(), []);

    private static OrphanEntityBinding<Row<T>, long> Orphan<T>(EntityDescriptor descriptor) =>
        new(descriptor, static row => [row.Id, row.Version, row.Note], static row => row.Id);

    [Fact(DisplayName = "AC-120/121 a public graph-save binding of a generated-key or versioned entity is refused")]
    public void A_graph_binding_of_the_write_model_is_refused()
    {
        Assert.Equal(GraphSaveError.UnsupportedMapping,
            Assert.Throws<GraphSaveException>(() => Graph<GraphGenerated>(Descriptor<GraphGenerated>("generated"))).Error);
        Assert.Equal(GraphSaveError.UnsupportedMapping,
            Assert.Throws<GraphSaveException>(() => Graph<GraphVersioned>(Descriptor<GraphVersioned>("version"))).Error);
    }

    [Fact(DisplayName = "AC-121 a graph-save binding whose registered descriptor declares a row version afterwards is refused")]
    public void A_late_version_refuses_the_graph_binding()
    {
        var descriptor = Descriptor<GraphLate>(null);
        OrmMeta.Register<Row<GraphLate>>(descriptor);
        var binding = Graph<GraphLate>(descriptor);
        GraphSaveModel.Register(binding);

        descriptor.RowVersion("Version");

        Assert.Equal(GraphSaveError.UnsupportedMapping,
            Assert.Throws<GraphSaveException>(() => GraphSaveModel.Register(binding)).Error);
    }

    [Fact(DisplayName = "AC-120/121 a public orphan binding of a generated-key or versioned entity is refused")]
    public void An_orphan_binding_of_the_write_model_is_refused()
    {
        Assert.Equal(OrphanError.UnsupportedMapping,
            Assert.Throws<OrphanException>(() => Orphan<OrphanGenerated>(Descriptor<OrphanGenerated>("generated"))).Error);
        Assert.Equal(OrphanError.UnsupportedMapping,
            Assert.Throws<OrphanException>(() => Orphan<OrphanVersioned>(Descriptor<OrphanVersioned>("version"))).Error);
    }

    [Fact(DisplayName = "AC-120 an orphan binding whose registered descriptor declares a generated key afterwards is refused")]
    public void A_late_generated_key_refuses_the_orphan_binding()
    {
        var descriptor = Descriptor<OrphanLate>(null);
        OrmMeta.Register<Row<OrphanLate>>(descriptor);
        var binding = Orphan<OrphanLate>(descriptor);
        OrphanModel.RegisterEntity(binding);

        descriptor.GeneratedKey();

        Assert.Equal(OrphanError.UnsupportedMapping,
            Assert.Throws<OrphanException>(() => OrphanModel.RegisterEntity(binding)).Error);
    }
}
