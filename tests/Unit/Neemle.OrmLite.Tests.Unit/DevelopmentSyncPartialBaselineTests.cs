// §803 reviewer test of ORML-118 (FULL, round 1), admitted as written; the only edits are this header, the Skip constant and its use.
// HELD (§803.8): ORML-355 owes the resume of an interrupted baseline; the test is allow-listed in tests/unit-allowlist.txt
// and must pass when ORML-355 lands.
// Witness: F3: a retry after an interrupted baseline returned NoOp and left the index and reconcile receipts unrecorded.
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class DevelopmentSyncPartialBaselineTests
{
    private const string Held = "HELD (§803.8): ORML-355 owes the resume of an interrupted baseline history.";

    [Fact(Skip = Held)]
    public async Task A_successful_retry_finishes_interrupted_baseline_history()
    {
        const string token = "attack_partial";
        var model = OrmSchema.Of(token,
            EntityDescriptor.Of("Item", "partial_items", true)
                .Property("Id", "id", ColumnType.Int32, false, true)
                .Property("Note", "note", ColumnType.Text, true, false));

        var database = new ScriptedSchemaProvider();
        database.Model.AddRange(model.Entities);
        await using var source = database.Source();
        await using var db = new OrmContext(source, database);

        var execute = source.Executing;
        var injected = new InvalidOperationException("injected index receipt failure");
        source.Executing = (sql, values) =>
        {
            if (sql.StartsWith(
                    "INSERT INTO \"schema_migrations\"",
                    StringComparison.Ordinal)
                && values.Count > 0
                && Equals(values[0], OrmSchema.IndexesPrefix + token))
                throw injected;

            execute(sql, values);
        };

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Same(injected, failure);
        Assert.Contains(OrmSchema.BaselinePrefix + token, database.Applied);
        Assert.DoesNotContain(OrmSchema.IndexesPrefix + token, database.Applied);
        Assert.Contains("commit", source.Finished);

        source.Executing = execute;
        await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.All(model.Contributions(),
            contribution => Assert.Contains(contribution.Version, database.Applied));
    }
}
