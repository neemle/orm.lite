// §803 FULL proposal (ORML-119/120/121/127, FULL pass 3, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class PostgresIdentityPolicyP3Tests
{
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Identity_policy_drift_requires_manual_review(
        bool changeGenerationMode)
    {
        Skip.If(!PostgresEngine.Available,
            "PostgreSQL integration harness is unavailable.");

        var engine = new PostgresEngine();
        try
        {
            await engine.InitializeAsync();

            // This engine owns a new database for this test case.
            await engine.ScalarAsync(
                "DROP SCHEMA public CASCADE; CREATE SCHEMA public;");

            var descriptor = EntityDescriptor.Of(
                    "IdentityRow", "p3_identity", true)
                .Property("Id", "id", ColumnType.Int64, false, true)
                .Property("Note", "note", ColumnType.Text, true, false)
                .GeneratedKey();

            var schema = OrmSchema.Of("p3_identity", descriptor);
            await engine.Db.MigrateAsync(schema.Contributions());

            var target = new SchemaDiffTarget(
                schema,
                "p3-v1",
                new("p3-identity", "public", ["p3_identity"]),
                new(8, 40, 400, 20, 500));

            var baseline = Diff.Compare(
                target, await Diff.ObserveAsync(engine.Db, target));
            Assert.Equal(SchemaDiffStatus.NoOp, baseline.Status);

            if (changeGenerationMode)
            {
                await engine.ScalarAsync(
                    "ALTER TABLE p3_identity " +
                    "ALTER COLUMN id SET GENERATED ALWAYS;");
            }
            else
            {
                await engine.ScalarAsync(
                    "ALTER SEQUENCE p3_identity_id_seq " +
                    "MAXVALUE 2 CYCLE;");
            }

            var changed = Diff.Compare(
                target, await Diff.ObserveAsync(engine.Db, target));

            Assert.Equal(
                SchemaDiffStatus.ManualRequired, changed.Status);
        }
        finally
        {
            await engine.DisposeAsync();
        }
    }
}
