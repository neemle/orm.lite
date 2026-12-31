using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OneToOne;

public sealed class OneToOneSingleTableBaselineTests
{
    private static EntityDescriptor Member(string type, bool managed, string? value) =>
        EntityDescriptor.Of(type, "stf_shapes", managed)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Discriminator("kind", value);

    private static EntityDescriptor Principal() => EntityDescriptor.Of("P", "stf_p", true)
        .Property("Id", "id", ColumnType.Int32, false, true);

    private static EntityDescriptor Dependent() => EntityDescriptor.Of("D", "stf_d", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("ParentId", "parent_id", ColumnType.Int32, true, false)
        .OneToOne(new(new("D", "ParentId", "parent_id"), new("P", "id", "Parent", "Child"),
            new("fk_stf", "uq_stf", ReferentialAction.Restrict)));

    [Fact(DisplayName = "a one-to-one pair beside a single-table family builds its baseline, family table once")]
    public void A_pair_beside_a_family_builds_its_baseline()
    {
        var schema = OrmSchema.Of("StfPair", Principal(), Dependent(),
            Member("Shape", true, null), Member("Circle", false, "circle"), Member("Square", false, "square"));

        var baseline = schema.Baseline();

        var tables = baseline.OfType<CreateTable>().ToArray();
        Assert.Single(tables, t => t.Table == "stf_shapes");
        Assert.Single(tables.Single(t => t.Table == "stf_d").Constraints!);
        var unique = Assert.Single(baseline.OfType<CreateIndex>());
        Assert.Equal(("uq_stf", "stf_d", true), (unique.Index, unique.Table, unique.Unique));
    }

    [Fact(DisplayName = "a pair on a discriminated descriptor with no family root still builds its baseline")]
    public void A_pair_without_a_family_root_builds_its_baseline()
    {
        var dependent = Dependent().Discriminator("kind", "special");

        var baseline = OrmSchema.Of("StfRootless", Principal(), dependent).Baseline();

        var table = Assert.Single(baseline.OfType<CreateTable>(), t => t.Table == "stf_d");
        Assert.Single(table.Constraints!);
        Assert.Single(baseline.OfType<CreateIndex>());
    }
}
