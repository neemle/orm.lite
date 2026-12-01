// §803 FULL proposal (ORML-292, FULL, round 2); placed unchanged except that the test is HELD (see Held).
using System.Data.Common;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class ConstraintClassifierReuseTests(PostgresEngine engine)
    : EngineTests<PostgresEngine>(engine)
{
    // HELD (§803.8): the routing item ORML-348 owes the fix, so this test cannot pass at this commit. Remove this
    // constant and the Skip that names it when ORML-348 lands; the test must then pass.
    private const string Held = "HELD (§803.8): ORML-348 owes the fix. A command's classifier binding outlives its use and wins over the unit-of-work binding (803 FULL round 2 F1).";

    [SkippableTheory(Skip = Held)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task History_revert_uses_its_current_provider(
        bool unitClassifies)
    {
        var db = Db;

        await using (var connection = Engine.Raw())
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE UNIQUE INDEX IF NOT EXISTS uq_cv_reuse_title " +
                "ON it_soft_docs (title)";
            await command.ExecuteNonQueryAsync();
        }

        var originalTitle = "original-" + Guid.NewGuid().ToString("N");
        var document = new SoftDoc
        {
            Id = Guid.NewGuid(),
            Title = originalTitle,
        };
        await SoftDocOrm.InsertAsync(db, document);

        document.Title = "changed-" + Guid.NewGuid().ToString("N");
        await SoftDocOrm.UpdateAsync(db, document);

        var version = Assert.Single(await RowHistoryRead.VersionsAsync(
            db, "it_soft_docs", document.Id));

        // Reverting the first document now violates a real unique index.
        await SoftDocOrm.InsertAsync(db, new SoftDoc
        {
            Id = Guid.NewGuid(),
            Title = originalTitle,
        });

        var entry = Assert.Single(
            OrmMeta.SoftTypedEntries(),
            candidate => candidate.ClrType == typeof(SoftDoc));

        ISqlProvider silent = new SilentProvider(db.Provider);
        await using var unitContext = new OrmContext(
            db.DataSource, unitClassifies ? db.Provider : silent);
        await using var primingContext = new OrmContext(
            db.DataSource, unitClassifies ? silent : db.Provider);
        await using var unit = await UnitOfWork.BeginAsync(unitContext);

        DbCommand recycled;
        using (var command = unit.Connection.CreateCommand())
            recycled = command;

        // Successful ORM write binds the opposite provider to the command.
        await ParentOrm.InsertAsync(
            primingContext,
            unit.Connection,
            new Parent { Id = Guid.NewGuid() });

        // Establish that the actual Npgsql driver recycled the object.
        using (var command = unit.Connection.CreateCommand())
            Assert.Same(recycled, command);

        var error = await Record.ExceptionAsync(() =>
            RowHistoryRevert.RevertAsync(
                unit, entry, document.Id, version.Id,
                Guid.Empty, includeStatus: false));

        if (unitClassifies)
        {
            var violation =
                Assert.IsType<ConstraintViolationException>(error);
            Assert.Equal(ConstraintViolationKind.Unique, violation.Kind);
            Assert.Equal(
                "23505",
                Assert.IsType<PostgresException>(
                    violation.InnerException).SqlState);
        }
        else
        {
            Assert.Equal(
                "23505", Assert.IsType<PostgresException>(error).SqlState);
        }
    }

    // An ordinary decorator that has not adopted the new default member.
    private sealed class SilentProvider(ISqlProvider inner) : ISqlProvider
    {
        public string Id => inner.Id;
        public CapabilitySet Capabilities => inner.Capabilities;
        public ISerializer CreateSerializer() => inner.CreateSerializer();
        public Node Lower(Node tree) => inner.Lower(tree);
    }
}
