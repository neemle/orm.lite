// §803 reviewer test of ORML-126 (FULL, round 2), admitted as written; the only edits are this header.
// Witness: R2-F2: a string registration paused in its mapper while a descriptor registration completed left the string
//   table name with Materialized == true.
using System;
using System.Threading;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class MaterializedRegistrationInterleavingTests
{
    private sealed class Row
    {
        public int Id { get; set; }
    }

    [Fact]
    public async Task Completed_registrations_do_not_mix_table_and_materialized_kind()
    {
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();

        OrmMeta.Register<Row>(
            "review_initial_table",
            static _ => "id",
            new[] { "id" });

        string PausingColumn(string property)
        {
            entered.Set();
            if (!resume.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Registration was not released.");
            return "id";
        }

        // SoftEntry construction invokes PausingColumn after clearing kind flags
        // but before publishing the replacement table mapping.
        var pending = Task.Run(() =>
            OrmMeta.Register<Row>(
                "review_race_table",
                PausingColumn,
                new[] { "id" },
                new SoftDeleteMeta(nameof(Row.Id))));

        try
        {
            Assert.True(
                entered.Wait(TimeSpan.FromSeconds(10)),
                "String registration did not reach its mapper.");

            OrmMeta.Register<Row>(
                EntityDescriptor
                    .Of(typeof(Row).FullName!, "review_race_snapshot", false)
                    .Property(nameof(Row.Id), "id",
                        ColumnType.Int32, false, false)
                    .MaterializedView());
        }
        finally
        {
            resume.Set();
            await pending;
        }

        Assert.Equal("review_race_table", OrmMeta.Get(typeof(Row)).Table);

        var definition = new MigrationBuilder(PostgresProvider.Instance)
            .From<Row>()
            .AsView<Row>(columns => columns.Column(v => v.Id, r => r.Id));

        Assert.Equal("review_race_table", definition.View);
        Assert.False(
            definition.Materialized,
            "The table mapping came from string registration, which declares no materialized view.");
    }
}
