using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-253 (fresh §803 pass 3 P3-F1): a declared composite key names every key property exactly once, so no keyed
/// statement can match on part of the key. The declaration is copied, and a key flag added later is checked again.
/// </summary>
public sealed class CompositeKeyDeclarationTests
{
    private static EntityDescriptor Rows() => EntityDescriptor.Of("Row", "p3_rows", true)
        .Property("Tenant", "tenant", ColumnType.Int64, false, true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Note", "note", ColumnType.Text, false, false);

    [Theory(DisplayName = "AC-119-01 a composite key that is not every key property exactly once is refused, and update and delete run no SQL")]
    [InlineData("Tenant,Missing")]
    [InlineData("Tenant,Tenant")]
    [InlineData("Tenant")]
    [InlineData("Tenant,Id,Note")]
    [InlineData("Tenant,Note")]
    public async Task An_incomplete_declaration_is_refused(string declared)
    {
        var order = declared.Split(',');
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();
        var descriptor = Rows().CompositeKey(order);

        var read = Assert.Throws<InvalidOperationException>(() => descriptor.KeyColumns);
        var update = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.UpdateAsync(db, descriptor, [7L, 9L, "changed"]));
        var delete = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.DeleteEntityAsync(db, descriptor, [7L, 9L]));

        Assert.Equal("Row declares the composite key (" + string.Join(", ", order) + ") over the key properties "
            + "(Tenant, Id); a composite key names every key property exactly once.", read.Message);
        Assert.Equal(read.Message, update.Message);
        Assert.Equal(read.Message, delete.Message);
        Assert.Empty(store.Executed);
    }

    [Theory(DisplayName = "AC-119-01 a composite key that names every key property once is taken in the declared order")]
    [InlineData("Tenant,Id")]
    [InlineData("Id,Tenant")]
    public void A_complete_declaration_keeps_its_order(string declared)
    {
        var order = declared.Split(',');
        var descriptor = Rows().CompositeKey(order);

        Assert.Equal(order, descriptor.KeyColumns.Select(c => c.Property));
    }

    [Fact(DisplayName = "AC-119-01 the composite key is a copy of the list given, so a later change to that list changes nothing")]
    public void The_declaration_is_copied()
    {
        string[] order = ["Tenant", "Id"];
        var descriptor = Rows().CompositeKey(order);

        order[1] = "Tenant";

        Assert.Equal(["Tenant", "Id"], descriptor.KeyColumns.Select(c => c.Property));
    }

    [Fact(DisplayName = "AC-119-01 a key property added after the composite key is checked again: the declaration no longer names it")]
    public void A_later_key_flag_is_checked_again()
    {
        var descriptor = Rows().CompositeKey("Tenant", "Id");
        Assert.Equal(2, descriptor.KeyColumns.Count);

        descriptor.Property("Region", "region", ColumnType.Int64, false, true);

        Assert.Throws<InvalidOperationException>(() => descriptor.KeyColumns);
    }

    [Fact(DisplayName = "AC-119-01 a null composite key list is refused")]
    public void A_null_declaration_is_refused() =>
        Assert.Equal("properties",
            Assert.Throws<ArgumentNullException>(() => Rows().CompositeKey(null!)).ParamName);
}
