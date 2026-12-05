// §803 FULL proposal (ORML-119/120/121/127, FULL, round 2); placed unchanged except mechanical fixes for QA execution.
using System.Collections.Generic;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

public sealed class IdentityNameCollisionRound2Tests
{
    private static SchemaFact<IReadOnlyList<SchemaObjectStamp>> None() =>
        SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known([]);

    private static SchemaObservedTable Missing(string name) =>
        new(name, SchemaFact<bool>.Known(false), [],
            new(None(), None(), None(), None()) { ForeignKeys = SchemaCreatedInventory.NoKeys() });

    [Fact]
    public void Identity_sequence_cannot_occupy_another_requested_table_name()
    {
        const string profile = "postgres:schema-diff-v1";
        var items = EntityDescriptor.Of("Item", "items", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, true, false)
            .GeneratedKey();
        var collision = EntityDescriptor.Of("Other", "items_id_seq", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, true, false);

        var target = new SchemaDiffTarget(
            OrmSchema.Of("r2_collision", items, collision),
            "v1",
            new("r2-collision", "public", ["items", "items_id_seq"]),
            new(8, 40, 400, 20, 500));

        var observation = SchemaDiffObservation.FromFacts(
            new("unit-database", profile, true),
            [Missing("items"), Missing("items_id_seq")],
            new(
                SchemaFact<bool>.Known(false),
                SchemaFact<IReadOnlyList<string>>.Known([])),
            new(target, profile));

        var report = Diff.Compare(target, observation);

        Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
    }
}
