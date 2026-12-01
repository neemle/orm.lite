// §803 reviewer test of ORML-126 (FULL, round 1), admitted as written; the only edits are this header and the Nodes import.
// Witness: F2: re-registering a materialized type by the string overload left the materialized flag set (expected 0 opens, actual 1).
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class MaterializedRegistrationResetTests
{
    private sealed class RemappedRow
    {
        public int Id { get; set; }
    }

    [Fact]
    public async Task String_registration_clears_previous_materialized_status()
    {
        OrmMeta.Register<RemappedRow>(
            EntityDescriptor.Of(
                    typeof(RemappedRow).FullName!, "review_old_snapshot", false)
                .Property(nameof(RemappedRow.Id), "id",
                    ColumnType.Int32, false, false)
                .MaterializedView());

        OrmMeta.Register<RemappedRow>(
            "review_remapped_table",
            static property => property == nameof(RemappedRow.Id)
                ? "id"
                : throw new ArgumentOutOfRangeException(nameof(property)),
            new[] { "id" });

        await using var source = new RecordingDataSource();
        await using var db = new OrmContext(source, PostgresProvider.Instance);

        var error = await Record.ExceptionAsync(
            () => db.RefreshMaterializedViewAsync<RemappedRow>());

        Assert.Equal(0, source.Opened);
        Assert.Empty(source.Executed);
        var refusal = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains(
            "'review_remapped_table' is not a materialized view",
            refusal.Message,
            StringComparison.Ordinal);
    }
}
