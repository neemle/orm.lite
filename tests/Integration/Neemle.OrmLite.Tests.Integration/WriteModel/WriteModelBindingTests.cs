using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-120/121 (fresh pass round 1, R1-F1/R1-F2) on SQLite: a graph save and an orphan replacement write the keys they
/// are given and check no version, so a binding supplied through the public API for an entity with a database-generated
/// key or a row version is refused, and so is one whose registered descriptor declares either afterwards; the stored row
/// is never touched. Each test uses a database file of its own.
/// </summary>
public sealed class WriteModelBindingTests : IAsyncLifetime
{
    static WriteModelBindingTests() => global::Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();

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

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-it-binding-").FullName;

    private OrmContext? _db;

    public async Task InitializeAsync() =>
        _db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(_folder, "b.db") });

    public async Task DisposeAsync()
    {
        await _db!.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task<object?> RunAsync(string sql)
    {
        await using var conn = new SqliteConnection("Data Source=" + Path.Combine(_folder, "b.db") + ";Pooling=False");
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync();
    }

    // The table of the marker, built plain and holding one row, version 1; the descriptor carries the flag asked for.
    private async Task<EntityDescriptor> TableAsync<TMarker>(string? flag)
    {
        var table = "it_" + typeof(TMarker).Name.ToLowerInvariant();
        EntityDescriptor Plain() => EntityDescriptor.Of(typeof(Row<TMarker>).FullName!, table, true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Version", "version", ColumnType.Int64, false, false)
            .Property("Note", "note", ColumnType.Text, false, false);
        await _db!.MigrateAsync(OrmSchema.Of(table, Plain()).Contributions());
        await RunAsync("INSERT INTO " + table + " (id, version, note) VALUES (1, 1, 'stored')");
        var descriptor = Plain();
        if (flag == "generated") descriptor.GeneratedKey();
        if (flag == "version") descriptor.RowVersion("Version");
        return descriptor;
    }

    private Task<object?> StoredAsync<TMarker>() =>
        RunAsync("SELECT note || ':' || version FROM it_" + typeof(TMarker).Name.ToLowerInvariant() + " WHERE id = 1");

    private static GraphSaveEntityBinding<Row<T>, long> Graph<T>(EntityDescriptor descriptor) =>
        new(descriptor, static row => [row.Id, row.Version, row.Note], static row => row.Id, static _ => new Row<T>(), []);

    private static OrphanEntityBinding<Row<T>, long> Orphan<T>(EntityDescriptor descriptor) =>
        new(descriptor, static row => [row.Id, row.Version, row.Note], static row => row.Id);

    private static GraphSavePlan Plan() => new(GraphSaveIntents.Empty, GraphSavePermissions.None,
        new GraphSaveLimits(new GraphSaveTraversalLimits(1, 1, 1), new GraphSaveWorkLimits(1, 1, 1)));

    [Fact(DisplayName = "AC-120/121 a public graph-save binding of a generated-key or versioned entity is refused; the row is untouched")]
    public async Task A_graph_binding_of_the_write_model_is_refused()
    {
        var generated = await TableAsync<GraphGenerated>("generated");
        var versioned = await TableAsync<GraphVersioned>("version");

        Assert.Equal(GraphSaveError.UnsupportedMapping,
            Assert.Throws<GraphSaveException>(() => Graph<GraphGenerated>(generated)).Error);
        Assert.Equal(GraphSaveError.UnsupportedMapping,
            Assert.Throws<GraphSaveException>(() => Graph<GraphVersioned>(versioned)).Error);
        Assert.Equal("stored:1", await StoredAsync<GraphGenerated>());
        Assert.Equal("stored:1", await StoredAsync<GraphVersioned>());
    }

    [Fact(DisplayName = "AC-121 a graph save through a binding whose descriptor declared a row version afterwards writes nothing")]
    public async Task A_late_version_refuses_the_graph_save()
    {
        var descriptor = await TableAsync<GraphLate>(null);
        OrmMeta.Register<Row<GraphLate>>(descriptor);
        GraphSaveModel.Register(Graph<GraphLate>(descriptor));
        descriptor.RowVersion("Version");

        var error = await Assert.ThrowsAsync<GraphSaveException>(() => GraphSave.SaveAsync(_db!,
            new GraphSaveRequest<Row<GraphLate>>(new Row<GraphLate> { Id = 1, Version = 1, Note = "stale" },
                GraphSaveIntent.Update, Plan())));

        Assert.Equal(GraphSaveError.UnsupportedMapping, error.Error);
        Assert.Equal("stored:1", await StoredAsync<GraphLate>());
    }

    [Fact(DisplayName = "AC-120/121 a public orphan binding of a generated-key or versioned entity is refused; the row is untouched")]
    public async Task An_orphan_binding_of_the_write_model_is_refused()
    {
        var generated = await TableAsync<OrphanGenerated>("generated");
        var versioned = await TableAsync<OrphanVersioned>("version");

        Assert.Equal(OrphanError.UnsupportedMapping,
            Assert.Throws<OrphanException>(() => Orphan<OrphanGenerated>(generated)).Error);
        Assert.Equal(OrphanError.UnsupportedMapping,
            Assert.Throws<OrphanException>(() => Orphan<OrphanVersioned>(versioned)).Error);
        Assert.Equal("stored:1", await StoredAsync<OrphanGenerated>());
        Assert.Equal("stored:1", await StoredAsync<OrphanVersioned>());
    }

    [Fact(DisplayName = "AC-120 an orphan binding whose descriptor declared a generated key afterwards is refused; the row is untouched")]
    public async Task A_late_generated_key_refuses_the_orphan_binding()
    {
        var descriptor = await TableAsync<OrphanLate>(null);
        OrmMeta.Register<Row<OrphanLate>>(descriptor);
        var binding = Orphan<OrphanLate>(descriptor);
        OrphanModel.RegisterEntity(binding);
        descriptor.GeneratedKey();

        Assert.Equal(OrphanError.UnsupportedMapping,
            Assert.Throws<OrphanException>(() => OrphanModel.RegisterEntity(binding)).Error);
        Assert.Equal("stored:1", await StoredAsync<OrphanLate>());
    }
}
