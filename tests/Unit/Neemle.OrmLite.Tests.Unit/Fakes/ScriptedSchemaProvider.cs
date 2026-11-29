using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Fakes;

// A schema-diff provider double that reports a scripted database: the tables it holds (as descriptors), the applied
// migration versions, whether a table's existence is unknown and whether the observation is consistent. It renders
// through the SQLite serializer and reports the SQLite physical profile, so the comparison rules are the real ones.
// Through Source() the database follows what runs against it: a statement that names a Model table brings that table
// to the Model's shape, a history insert records its version, and the history query reads the applied versions.
internal sealed class ScriptedSchemaProvider : ISqlProvider, ISchemaDiffProvider
{
    public string Id => "sqlite";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

    public Node Lower(Node tree) => SqliteProvider.Instance.Lower(tree);

    public IMigrationPlanner Planner => new ScriptedPlanner(new StatementPlanner(this));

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
            SchemaFact<IReadOnlyList<string>>.Known(Applied.Order(StringComparer.Ordinal).ToList()));
        return Task.FromResult(SchemaDiffObservation.FromFacts(
            new("scripted", Id + ":schema-diff-v1", Consistent), tables, history, request));
    }

    public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(DbConnection connection, SchemaDiffInspection request,
        CancellationToken ct) => Task.FromResult<ISchemaDiffApplySession>(new Session(this, request));

    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;

    public List<EntityDescriptor> Model { get; } = [];

    public RecordingDataSource Source() => new()
    {
        Executing = Apply,
        Reading = _ => Applied.Order(StringComparer.Ordinal).ToList(),
    };

    private void Apply(string sql, IReadOnlyList<object?> values)
    {
        if (sql.StartsWith("INSERT INTO \"" + MigrationRunner.HistoryTable + "\"", StringComparison.Ordinal))
        {
            Applied.Add((string)values[0]!);
            return;
        }
        foreach (var entity in Model.Where(e => sql.Contains("\"" + e.Table + "\"", StringComparison.Ordinal)))
        {
            Tables.RemoveAll(t => t.Table == entity.Table);
            Tables.Add(entity);
        }
    }

    // The scripted database holds no index and the models it serves declare none, so reconciling the indexes (which
    // SQLite plans against its live catalog) runs nothing; every other operation plans as the statement planner does.
    private sealed class ScriptedPlanner(StatementPlanner statements) : IMigrationPlanner
    {
        public void Validate(IReadOnlyList<Node> operations) => statements.Validate(operations);

        public async ValueTask<IMigrationUnit> BeginUnitAsync(DbConnection connection, IReadOnlyList<Node> operations,
            CancellationToken ct) => new Unit(await statements.BeginUnitAsync(connection, operations, ct));

        private sealed class Unit(IMigrationUnit inner) : IMigrationUnit
        {
            public Task<IReadOnlyList<Statement>> PlanAsync(Node operation, DbTransaction transaction, CancellationToken ct) =>
                operation is ReconcileIndexes ? Task.FromResult<IReadOnlyList<Statement>>([])
                    : inner.PlanAsync(operation, transaction, ct);

            public Task VerifyAsync(DbTransaction transaction, CancellationToken ct) => inner.VerifyAsync(transaction, ct);

            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }

    // The apply session observes the scripted database inside the unit's transaction and plans a strict create the
    // way the SQLite session does: through the serializer's schema-diff create.
    private sealed class Session(ScriptedSchemaProvider owner, SchemaDiffInspection request) : ISchemaDiffApplySession
    {
        public Task<SchemaDiffObservation> GuardAndInspectAsync(DbTransaction transaction, CancellationToken ct) =>
            owner.InspectAsync(transaction.Connection!, request, ct);

        public Task<IReadOnlyList<Statement>> PlanStrictCreateAsync(CreateTable operation, DbTransaction transaction,
            CancellationToken ct)
        {
            var lowered = (CreateTable)owner.Lower(operation);
            var written = ((ISchemaDiffDdlSerializer)owner.CreateSerializer()).SerializeStrictCreate(lowered);
            return Task.FromResult<IReadOnlyList<Statement>>([new(written.Text, written.Parameters.ToArray(), StatementKind.Ddl)]);
        }

        public Task<SchemaRestoration> RestoreAndVerifyAsync(CancellationToken ct) =>
            Task.FromResult(SchemaRestoration.Restored);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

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
    // it (empty text, zero, false). They report no index, so a table the apply creates has an integer key: a text key
    // also brings SQLite's automatic primary-key index, which the Integration tier checks on real SQLite.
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
