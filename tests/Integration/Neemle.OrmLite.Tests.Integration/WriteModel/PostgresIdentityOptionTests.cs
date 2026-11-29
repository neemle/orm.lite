using Neemle.OrmLite.Nodes;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-255 on a real PostgreSQL, the QA round 2 gap (mutant R14): each sequence option of the baseline identity
/// policy is compared, so a CACHE, START, INCREMENT or MINVALUE other than the baseline's is identity-policy and needs
/// a manual review, while the baseline-built table re-diffs to NoOp. Each case owns a new database.
/// </summary>
public sealed class PostgresIdentityOptionTests
{
    [SkippableTheory(DisplayName = "ORML-255 a non-baseline CACHE, START, INCREMENT or MINVALUE of the identity is identity-policy (ManualRequired)")]
    [InlineData("CACHE 20")]
    [InlineData("START WITH 5")]
    [InlineData("INCREMENT BY 2")]
    [InlineData("MINVALUE 0")]
    public async Task A_non_baseline_option_needs_a_manual_review(string option)
    {
        Skip.If(!PostgresEngine.Available, Engine.PostgresVariable + " is not set");
        var engine = new PostgresEngine();
        try
        {
            await engine.InitializeAsync();
            await engine.ScalarAsync("DROP SCHEMA public CASCADE; CREATE SCHEMA public;");
            var schema = OrmSchema.Of("r14_identity", EntityDescriptor.Of("OptionRow", "r14_identity", true)
                .Property("Id", "id", ColumnType.Int64, false, true)
                .Property("Note", "note", ColumnType.Text, true, false)
                .GeneratedKey());
            await engine.Db.MigrateAsync(schema.Contributions());
            var target = new SchemaDiffTarget(schema, "r14-v1", new("r14-identity", "public", ["r14_identity"]),
                new(8, 40, 400, 20, 500));
            Assert.Equal(SchemaDiffStatus.NoOp, Diff.Compare(target, await Diff.ObserveAsync(engine.Db, target)).Status);

            await engine.ScalarAsync("ALTER SEQUENCE r14_identity_id_seq " + option);
            var changed = Diff.Compare(target, await Diff.ObserveAsync(engine.Db, target));

            Assert.Equal(SchemaDiffStatus.ManualRequired, changed.Status);
            Assert.Equal("identity-policy", Assert.Single(changed.Changes).Category);
        }
        finally
        {
            await engine.DisposeAsync();
        }
    }
}
