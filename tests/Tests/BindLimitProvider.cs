using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests;

// A provider that answers every question as the provider it wraps does, except for how many bind parameters one
// statement may carry; the chunking and refusal tests pick that limit instead of waiting for 65535 rows.
public sealed class BindLimitProvider(ISqlProvider inner, int maxBindParameters, ISqlProvider? classifier = null) : ISqlProvider
{
    public string Id => inner.Id;

    public CapabilitySet Capabilities => inner.Capabilities;

    public int MaxBindParameters => maxBindParameters;

    public IMigrationPlanner? Planner => inner.Planner;

    public ISerializer CreateSerializer() => inner.CreateSerializer();

    public Node Lower(Node tree) => inner.Lower(tree);

    // A wrapper passes the constraint-violation call on, or its context would throw the driver's exceptions (ORML-292).
    // A wrapped fixture that knows no driver can name the provider of the driver the test runs on.
    public ConstraintViolationException? ClassifyConstraintViolation(DbException error) =>
        (classifier ?? inner).ClassifyConstraintViolation(error);

    public ISchemaCatalog CreateCatalog(DbConnection connection, DbTransaction? transaction = null) =>
        inner.CreateCatalog(connection, transaction);

    public void ValidateDataSource(string name, DbDataSource source) => inner.ValidateDataSource(name, source);

    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        inner.StampActorAsync(connection, actor, ct);

    public Task ClearActorAsync(DbConnection connection, CancellationToken ct) =>
        inner.ClearActorAsync(connection, ct);

    public ValueTask<ProviderTransaction> BeginTransactionAsync(
        DbConnection connection, DbDataSource source, CancellationToken ct = default) =>
        inner.BeginTransactionAsync(connection, source, ct);

    public ValueTask<ProviderTransaction> BeginMigrationUnitAsync(
        DbConnection connection, DbDataSource source, MigrationOptions options, CancellationToken ct = default) =>
        inner.BeginMigrationUnitAsync(connection, source, options, ct);

    public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default) =>
        inner.EnterWriteAsync(source, ct);
}
