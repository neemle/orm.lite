using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-119/120/121: the descriptor declarations of the write shapes. The generator validates them (ORMLITE040-042), so
/// the descriptor takes them as declared.
/// </summary>
public sealed class WriteDescriptorTests
{
    private static EntityDescriptor TwoKeys() => EntityDescriptor.Of("T", "t", true)
        .Property("A", "a", ColumnType.Int32, false, true)
        .Property("B", "b", ColumnType.Text, false, true)
        .Property("C", "c", ColumnType.Int64, false, false);

    [Fact(DisplayName = "AC-119-01 the key columns follow the declared order, not the column order")]
    public void Key_columns_follow_the_declared_order()
    {
        var d = TwoKeys().CompositeKey("B", "A");

        Assert.True(d.IsCompositeKey);
        Assert.Equal(["b", "a"], d.KeyColumns.Select(c => c.Column));
        Assert.Equal(["a", "b"], TwoKeys().KeyColumns.Select(c => c.Column));
        Assert.False(TwoKeys().IsCompositeKey);
    }

    [Fact(DisplayName = "AC-119-01 [Key] carries the part's Order, 0 when not given")]
    public void The_key_attribute_carries_its_order()
    {
        Assert.Equal(0, new KeyAttribute().Order);
        Assert.Equal(2, new KeyAttribute { Order = 2 }.Order);
    }

    [Fact(DisplayName = "AC-120-01 the generated descriptor declares a database-produced key")]
    public void A_generated_key_is_declared() => Assert.True(Shapes.Counter().KeyGenerated);

    [Fact(DisplayName = "AC-121-01 a row version is a column of the descriptor and leaves the SET list")]
    public void A_row_version_leaves_the_set_list()
    {
        var d = TwoKeys().CompositeKey("A", "B").RowVersion("C");

        Assert.Equal("c", d.Version!.Column);
        Assert.Empty(d.SetColumns);
    }

    [Fact(DisplayName = "AC-119-01 the key columns are built once per declaration and rebuilt when the declaration changes")]
    public void The_key_columns_are_cached()
    {
        var d = TwoKeys();
        var first = d.KeyColumns;

        Assert.Same(first, d.KeyColumns);
        d.CompositeKey("B", "A");
        Assert.Equal(["b", "a"], d.KeyColumns.Select(c => c.Column));
        d.Property("D", "d", ColumnType.Int32, false, true).CompositeKey("B", "A", "D");
        Assert.Equal(["b", "a", "d"], d.KeyColumns.Select(c => c.Column));
    }

    [Fact(DisplayName = "AC-119-01 a key property declared after the key columns were read is one of them (QA round 2, mutant R2M10)")]
    public void A_later_key_property_resets_the_key_columns()
    {
        var d = TwoKeys();
        Assert.Equal(["a", "b"], d.KeyColumns.Select(c => c.Column));

        d.Property("D", "d", ColumnType.Int32, false, true);

        Assert.Equal(["a", "b", "d"], d.KeyColumns.Select(c => c.Column));
    }

    [Fact(DisplayName = "AC-119-01 reading the key columns of an unchanged descriptor does not allocate per read")]
    public void Reading_the_key_columns_does_not_allocate()
    {
        var d = TwoKeys().CompositeKey("A", "B");
        for (var i = 0; i < 128; i++) GC.KeepAlive(d.KeyColumns);

        const int reads = 4096;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var count = 0;
        for (var i = 0; i < reads; i++) count += d.KeyColumns.Count;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(2 * reads, count);
        Assert.InRange(allocated, 0L, 64L * reads);
    }

    [Fact(DisplayName = "AC-119-02 a declared composite entity passes the foreign-key baseline beside an ordinary foreign key")]
    public void A_composite_entity_passes_the_foreign_key_baseline()
    {
        var parent = EntityDescriptor.Of("P", "parents", true).Property("Id", "id", ColumnType.Uuid, false, true);
        var child = EntityDescriptor.Of("C", "children", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("ParentId", "parent_id", ColumnType.Uuid, false, false)
            .ForeignKey(new ForeignKeyDescriptor("fk_child_parent", "parent_id", new ForeignKeyTarget("parents", "id"), ReferentialAction.Cascade));
        var undeclared = TwoKeys();

        var baseline = OrmSchema.Of("t", parent, child, Shapes.Line()).Baseline();

        Assert.Contains(baseline, n => n is CreateTable { Table: "lines" });
        Assert.ThrowsAny<Exception>(() => OrmSchema.Of("t", parent, child, undeclared).Baseline());
    }
}
