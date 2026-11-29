using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-264 (fresh §803 pass 3 round 2 P3R2-F1): the key declaration is validated in one place, the key columns, and
/// every keyed path reads it from there. An empty composite declaration is refused, so a delete cannot match on the row
/// version alone, and the single-key paths (get, delete, generated insert) refuse an invalid composite declaration
/// instead of using the sole key flag. Also the QA round 2 gap (mutant R2): a list that names every key property but
/// repeats one is refused.
/// </summary>
public sealed class KeyDeclarationEveryPathTests
{
    private static EntityDescriptor Versioned() => EntityDescriptor.Of("Document", "documents", true)
        .Property("Id", "id", ColumnType.Int64, false, false)
        .Property("Revision", "revision", ColumnType.Int64, false, false)
        .CompositeKey()
        .RowVersion("Revision");

    private static EntityDescriptor Single(params string[] order) => EntityDescriptor.Of("Document", "documents", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Note", "note", ColumnType.Text, true, false)
        .CompositeKey(order);

    [Fact(DisplayName = "ORML-264 an empty composite key is refused on every keyed path and no SQL runs")]
    public async Task An_empty_declaration_is_refused_everywhere()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();
        var descriptor = Versioned();

        var read = Assert.Throws<InvalidOperationException>(() => descriptor.KeyColumns);
        var delete = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.DeleteEntityAsync(db, descriptor, [], 1L));
        var update = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.UpdateAsync(db, descriptor, [7L, 1L]));
        var get = Assert.Throws<InvalidOperationException>(() => EntityStatements.GetByKey(descriptor, []));

        Assert.Equal("Document declares the composite key () over the key properties (); a composite key names every "
            + "key property exactly once.", read.Message);
        Assert.Equal(read.Message, delete.Message);
        Assert.Equal(read.Message, update.Message);
        Assert.Equal(read.Message, get.Message);
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "ORML-264 the single-key get, delete and generated insert refuse an invalid composite declaration and run no SQL")]
    public async Task The_single_key_paths_refuse_an_invalid_declaration()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();
        var descriptor = Single("Missing");
        var generated = Single("Missing").GeneratedKey();

        var sole = Assert.Throws<InvalidOperationException>(() => descriptor.SoleKey);
        var get = Assert.Throws<InvalidOperationException>(() => EntityStatements.Get(descriptor, 7L));
        var delete = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmExec.DeleteAsync(db, descriptor, 7L));
        var insert = Assert.Throws<InvalidOperationException>(() => EntityStatements.Insert(generated, [0L, "n"]));

        Assert.Equal("Document declares the composite key (Missing) over the key properties (Id); a composite key names "
            + "every key property exactly once.", sole.Message);
        Assert.Equal(sole.Message, get.Message);
        Assert.Equal(sole.Message, delete.Message);
        Assert.Equal(sole.Message, insert.Message);
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "ORML-264 a valid declaration keeps the sole key: one part has it, two parts and no key have none")]
    public void A_valid_declaration_keeps_the_sole_key()
    {
        var twoParts = EntityDescriptor.Of("Pair", "pairs", true)
            .Property("A", "a", ColumnType.Int64, false, true)
            .Property("B", "b", ColumnType.Int64, false, true);

        Assert.Equal("id", Single("Id").SoleKey!.Column);
        Assert.Equal("id", EntityDescriptor.Of("Plain", "plain", true)
            .Property("Id", "id", ColumnType.Int64, false, true).SoleKey!.Column);
        Assert.Null(twoParts.SoleKey);
        Assert.Null(twoParts.CompositeKey("B", "A").SoleKey);
        Assert.Null(EntityDescriptor.Of("Keyless", "keyless", true)
            .Property("Note", "note", ColumnType.Text, true, false).SoleKey);
    }

    [Fact(DisplayName = "ORML-264 a composite key that names every key property but repeats one is refused (QA mutant R2)")]
    public async Task A_repeat_that_names_every_key_is_refused()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();
        var descriptor = EntityDescriptor.Of("Row", "p3_rows", true)
            .Property("Tenant", "tenant", ColumnType.Int64, false, true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, false, false)
            .CompositeKey("Tenant", "Id", "Tenant");

        var read = Assert.Throws<InvalidOperationException>(() => descriptor.KeyColumns);
        var update = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.UpdateAsync(db, descriptor, [7L, 9L, "changed"]));
        var delete = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.DeleteEntityAsync(db, descriptor, [7L, 9L, 7L]));

        Assert.Equal("Row declares the composite key (Tenant, Id, Tenant) over the key properties (Tenant, Id); a "
            + "composite key names every key property exactly once.", read.Message);
        Assert.Equal(read.Message, update.Message);
        Assert.Equal(read.Message, delete.Message);
        Assert.Empty(store.Executed);
    }
}
