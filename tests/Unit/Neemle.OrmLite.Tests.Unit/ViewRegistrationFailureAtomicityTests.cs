// §803 reviewer test of ORML-126 (FULL, round 2), admitted as written; the only edits are this header.
// Witness: R2-F1: a failed string re-registration of a view type cleared its view flags, so Query.CompileUpdate() no
//   longer refused the write (ordinary and materialized case).
using System;
using System.Data.Common;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class ViewRegistrationFailureAtomicityTests
{
    private sealed class Row
    {
        public int Id { get; set; }
        public DateTime? DeletedAt { get; set; }
    }

    private sealed class NoIoSource : DbDataSource
    {
        public override string ConnectionString => "review-double";

        protected override DbConnection CreateDbConnection() =>
            throw new InvalidOperationException("This test must not open a connection.");
    }

    private static string ReplacementColumn(string property) =>
        property == nameof(Row.Id)
            ? "id"
            : throw new ArgumentOutOfRangeException(nameof(property));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_replacement_preserves_the_existing_view_write_guard(
        bool materialized)
    {
        const string originalName = "review_original_view";
        var descriptor = EntityDescriptor
            .Of(typeof(Row).FullName!, originalName, false)
            .Property(nameof(Row.Id), "id", ColumnType.Int32, false, false)
            .Property(nameof(Row.DeletedAt), "deleted_at",
                ColumnType.Timestamp, true, false);

        if (materialized)
            descriptor.MaterializedView();
        else
            descriptor.View();

        OrmMeta.Register<Row>(descriptor);

        using var source = new NoIoSource();
        await using var db = new OrmContext(source, PostgresProvider.Instance);

        // Establish that this mapping originally rejects query writes.
        var before = new Query<Row>(db, static _ => new Row())
            .Where(r => r.Id == 1)
            .Set(r => r.Id, 2);

        Assert.Throws<InvalidOperationException>(() => before.CompileUpdate());

        // The replacement cannot map its declared soft-delete property.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            OrmMeta.Register<Row>(
                "review_replacement_table",
                ReplacementColumn,
                new[] { "id" },
                new SoftDeleteMeta(nameof(Row.DeletedAt))));

        // Its mapping was never published, so the original view remains current.
        Assert.Equal(originalName, OrmMeta.Get(typeof(Row)).Table);

        var after = new Query<Row>(db, static _ => new Row())
            .Where(r => r.Id == 1)
            .Set(r => r.Id, 2);

        Assert.Throws<InvalidOperationException>(() => after.CompileUpdate());
    }
}
