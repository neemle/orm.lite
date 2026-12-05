// §803 reviewer test of ORML-118 (FULL, round 1), admitted as written; the only edits are this header and the
// removal of the Held constant and the Skip (it was HELD, §803.8, for ORML-354; ORML-354 landed and the test
// passes).
// Witness: F1: a table created between observation and apply was adopted on the baseline-absent route (the foreign table survived and Apply succeeded).
using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class DevelopmentSyncBaselineRaceTests
{
    [SkippableTheory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_table_created_after_observation_is_not_adopted(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var model = OrmSchema.Of("attack_race",
            EntityDescriptor.Of("Item", "raced_items", true)
                .Property("Id", "id", ColumnType.Text, false, true)
                .Property("Note", "note", ColumnType.Text, true, false));

        var adapter = new RacingProvider(scratch.Db.Provider, () =>
            scratch.ExecuteAsync(
                "CREATE TABLE raced_items (id text NOT NULL PRIMARY KEY);" +
                "INSERT INTO raced_items(id) VALUES ('foreign');"));
        await using var db = new OrmContext(scratch.Db.DataSource, adapter);

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.NotNull(failure);
        Assert.Equal("foreign",
            await scratch.ScalarAsync("SELECT id FROM raced_items"));
        await Assert.ThrowsAnyAsync<DbException>(() =>
            scratch.ScalarAsync("SELECT note FROM raced_items"));
    }

    private sealed class RacingProvider(
        ISqlProvider inner,
        Func<Task> afterObservation) : ISqlProvider, ISchemaDiffProvider
    {
        private Func<Task>? _afterObservation = afterObservation;

        public string Id => inner.Id;
        public CapabilitySet Capabilities => inner.Capabilities;
        public IMigrationPlanner? Planner => inner.Planner;
        public string? DefaultNamespace =>
            ((ISchemaDiffProvider)inner).DefaultNamespace;

        public ISerializer CreateSerializer() => inner.CreateSerializer();
        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(
            DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            inner.StampActorAsync(connection, actor, ct);

        public ValueTask<ProviderTransaction> BeginTransactionAsync(
            DbConnection connection, DbDataSource source,
            CancellationToken ct = default) =>
            inner.BeginTransactionAsync(connection, source, ct);

        public async Task<SchemaDiffObservation> InspectAsync(
            DbConnection connection, SchemaDiffInspection request,
            CancellationToken ct)
        {
            var observation = await ((ISchemaDiffProvider)inner)
                .InspectAsync(connection, request, ct);

            var action = _afterObservation;
            _afterObservation = null;
            if (action is not null) await action();

            return observation;
        }

        public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(
            DbConnection connection, SchemaDiffInspection request,
            CancellationToken ct) =>
            ((ISchemaDiffProvider)inner)
                .BeginDiffApplyAsync(connection, request, ct);
    }
}
