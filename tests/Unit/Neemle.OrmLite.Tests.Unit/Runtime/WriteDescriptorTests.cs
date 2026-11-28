using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>ORML-119/120/121: the descriptor declarations of the write shapes and their refusals.</summary>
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

    [Theory(DisplayName = "AC-119-04 a composite declaration must name every key property exactly once")]
    [InlineData("A")]
    [InlineData("A,A")]
    [InlineData("A,C")]
    [InlineData("A,B,C")]
    public void A_composite_declaration_names_every_key_once(string names) =>
        Assert.Throws<ArgumentException>(() => TwoKeys().CompositeKey(names.Split(',')));

    [Fact(DisplayName = "AC-119-01 [Key] carries the part's Order, 0 when not given")]
    public void The_key_attribute_carries_its_order()
    {
        Assert.Equal(0, new KeyAttribute().Order);
        Assert.Equal(2, new KeyAttribute { Order = 2 }.Order);
    }

    [Fact(DisplayName = "AC-119-04 a composite declaration refuses null")]
    public void A_composite_declaration_refuses_null() =>
        Assert.Throws<ArgumentNullException>(() => TwoKeys().CompositeKey(null!));

    [Theory(DisplayName = "AC-120-01 only a sole int or long key can be generated")]
    [InlineData(ColumnType.Int32, true)]
    [InlineData(ColumnType.Int64, true)]
    [InlineData(ColumnType.Uuid, false)]
    [InlineData(ColumnType.Text, false)]
    public void Only_an_integral_sole_key_is_generated(ColumnType type, bool accepted)
    {
        var d = EntityDescriptor.Of("G", "g", true).Property("Id", "id", type, false, true)
            .Property("Name", "name", ColumnType.Text, false, false);

        if (accepted) Assert.True(d.GeneratedKey().KeyGenerated);
        else Assert.Throws<InvalidOperationException>(() => d.GeneratedKey());
        Assert.Throws<InvalidOperationException>(() => TwoKeys().GeneratedKey());
        Assert.Throws<InvalidOperationException>(() => EntityDescriptor.Of("K", "k", true)
            .Property("Id", "id", ColumnType.Int64, false, true).GeneratedKey());
    }

    [Fact(DisplayName = "AC-121-01 a row version is a mapped non-nullable long that is not a key, and leaves the SET list")]
    public void A_row_version_is_a_plain_long()
    {
        var d = TwoKeys().CompositeKey("A", "B").RowVersion("C");

        Assert.Equal("c", d.Version!.Column);
        Assert.Empty(d.SetColumns);
        Assert.Throws<ArgumentException>(() => TwoKeys().RowVersion("A"));
        Assert.Throws<ArgumentException>(() => TwoKeys().RowVersion("Missing"));
        Assert.Throws<ArgumentException>(() => EntityDescriptor.Of("N", "n", true)
            .Property("Id", "id", ColumnType.Uuid, false, true).Property("V", "v", ColumnType.Int64, true, false).RowVersion("V"));
        Assert.Throws<ArgumentException>(() => EntityDescriptor.Of("N", "n", true)
            .Property("Id", "id", ColumnType.Uuid, false, true).Property("V", "v", ColumnType.Int32, false, false).RowVersion("V"));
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
