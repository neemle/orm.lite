using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Fakes;

// A schema-diff provider double that reports a scripted database: the tables it holds (as descriptors), the applied
// migration versions, whether a table's existence is unknown and whether the observation is consistent. It renders
// through the SQLite serializer and reports the SQLite physical profile, so the comparison rules are the real ones.
internal sealed class ScriptedSchemaProvider : ISqlProvider, ISchemaDiffProvider
{
    public string Id => "sqlite";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

    public string? DefaultNamespace => "main";

    public List<EntityDescriptor> Tables { get; } = [];

    public List<string> Applied { get; } = [];

    public string? UnknownTable { get; set; }

    public bool Consistent { get; set; } = true;

    public Task<SchemaDiffObservation> InspectAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct)
    {
        var tables = request.Target.Scope.OwnedTables.Select(Observe).ToList();
        var history = new SchemaObservationHistory(SchemaFact<bool>.Known(true),
            SchemaFact<IReadOnlyList<string>>.Known(Applied.ToList()));
        return Task.FromResult(SchemaDiffObservation.FromFacts(
            new("scripted", Id + ":schema-diff-v1", Consistent), tables, history, request));
    }

    public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct) => throw new NotSupportedException("the scripted provider applies nothing");

    private static SchemaFact<IReadOnlyList<SchemaObjectStamp>> None() => SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known([]);

    private SchemaObservedTable Observe(string name)
    {
        var facts = new SchemaObservedTableFacts(None(), None(), None(), None());
        if (name == UnknownTable) return new(name, SchemaFact<bool>.Unknown("scripted"), [], facts);
        var table = Tables.SingleOrDefault(t => t.Table == name);
        if (table is null) return new(name, SchemaFact<bool>.Known(false), [], facts);
        return new(name, SchemaFact<bool>.Known(true), table.Columns.Select(Column).ToList(), facts);
    }

    // The scripted tables hold text, int and bool columns, observed as the SQLite schema-diff reader reports what the
    // SQLite serializer writes (text, integer, boolean); a required nonkey column carries the default the baseline gives
    // it (empty text, zero, false).
    private static SchemaObservedColumn Column(ColumnDescriptor c) => new(
        c.Column,
        SchemaFact<SchemaStorageType>.Known(new(Storage(c.Type), null, null)),
        SchemaFact<bool>.Known(c.Nullable && !c.Key),
        SchemaFact<int>.Known(c.Key ? 1 : 0),
        new(SchemaFact<SchemaDefault>.Known(new(Default(c))),
            SchemaFact<bool>.Known(false), SchemaFact<bool>.Known(false), SchemaFact<string?>.Known(null)));

    private static string Storage(ColumnType type) => type switch
    {
        ColumnType.Bool => "boolean",
        ColumnType.Int32 => "integer",
        _ => "text",
    };

    private static SchemaDefaultKind Default(ColumnDescriptor c) =>
        c.Key || c.Nullable ? SchemaDefaultKind.None
        : c.Type switch
        {
            ColumnType.Bool => SchemaDefaultKind.False,
            ColumnType.Int32 => SchemaDefaultKind.Zero,
            _ => SchemaDefaultKind.EmptyText,
        };
}

// A provider that has no schema-diff support at all.
internal sealed class NoDiffProvider : ISqlProvider
{
    public string Id => "plain";

    public CapabilitySet Capabilities => CapabilitySet.Everything();

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();
}

// A provider that supports schema diff but names no default namespace (the interface default).
internal sealed class NoNamespaceProvider : ISqlProvider, ISchemaDiffProvider
{
    public string Id => "sqlite";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

    public Task<SchemaDiffObservation> InspectAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct) => throw new NotSupportedException();

    public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct) => throw new NotSupportedException();
}
