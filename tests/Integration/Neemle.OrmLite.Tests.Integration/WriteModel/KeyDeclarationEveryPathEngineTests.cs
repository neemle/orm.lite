using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-264 (fresh §803 pass 3 round 2 P3R2-F1) on a real engine: the key declaration is validated in one place and
/// every keyed path reads it from there. An empty composite key cannot delete a row by its version alone, the single-key
/// get, delete and generated insert refuse an invalid composite declaration, and a declaration that names every key
/// property but repeats one is refused (QA round 2 mutant R2). Nothing is written in any of these cases.
/// </summary>
public abstract class KeyDeclarationEveryPathEngineTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    // The it_docs table, described by hand with no key part and its row version.
    private static EntityDescriptor DocsWithoutKey() => EntityDescriptor.Of("Doc", "it_docs", true)
        .Property("Id", "id", ColumnType.Uuid, false, false)
        .Property("Version", "version", ColumnType.Int64, false, false)
        .Property("Title", "title", ColumnType.Text, false, false)
        .CompositeKey()
        .RowVersion("Version");

    // The it_tickets table, its sole key named wrongly by a composite declaration.
    private static EntityDescriptor TicketsMisnamed() => EntityDescriptor.Of("Ticket", "it_tickets", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Title", "title", ColumnType.Text, false, false)
        .CompositeKey("Missing");

    [SkippableFact(DisplayName = "ORML-264 an empty composite key with a row version does not delete by the version alone")]
    public async Task An_empty_declaration_deletes_nothing()
    {
        var db = Db;
        var doc = new Doc { Id = Guid.NewGuid(), Title = "kept-" + Guid.NewGuid().ToString("N") };
        await DocOrm.InsertAsync(db, doc);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.DeleteEntityAsync(db, DocsWithoutKey(), [], doc.Version));

        Assert.StartsWith("Doc declares the composite key () over the key properties ()", error.Message,
            StringComparison.Ordinal);
        Assert.Equal(doc.Title, (await DocOrm.GetAsync(db, doc.Id))!.Title);
    }

    [SkippableFact(DisplayName = "ORML-264 the single-key get, delete and generated insert refuse a composite declaration that misnames the key")]
    public async Task The_single_key_paths_touch_nothing()
    {
        var db = Db;
        var ticket = new Ticket { Title = "kept-" + Guid.NewGuid().ToString("N") };
        await TicketOrm.InsertAsync(db, ticket);
        var before = await Engine.ScalarAsync("SELECT COUNT(*) FROM it_tickets");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.GetAsync(db, TicketsMisnamed(), ticket.Id, _ => new Ticket()));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.DeleteAsync(db, TicketsMisnamed(), ticket.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.InsertAsync(db, TicketsMisnamed().GeneratedKey(), [0L, "inserted"]));

        Assert.Equal(before, await Engine.ScalarAsync("SELECT COUNT(*) FROM it_tickets"));
        Assert.Equal(ticket.Title, (await TicketOrm.GetAsync(db, ticket.Id))!.Title);
    }

    [SkippableFact(DisplayName = "ORML-264 the single-key get and delete still refuse a valid two-part key and a keyless descriptor")]
    public async Task The_single_key_paths_refuse_two_parts_and_no_key()
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "S1", Qty = 1 });
        var twoParts = EntityDescriptor.Of("Line", "it_lines", true)
            .Property("Code", "code", ColumnType.Text, false, true)
            .Property("OrderId", "order_id", ColumnType.Uuid, false, true)
            .Property("Qty", "qty", ColumnType.Int32, false, false)
            .CompositeKey("OrderId", "Code");
        var keyless = EntityDescriptor.Of("Line", "it_lines", true)
            .Property("Code", "code", ColumnType.Text, false, false)
            .Property("Qty", "qty", ColumnType.Int32, false, false);

        var composite = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.GetAsync(db, twoParts, order, _ => new Line()));
        var none = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmExec.DeleteAsync(db, keyless, "S1"));

        Assert.StartsWith("Line has more than one [Key] property", composite.Message, StringComparison.Ordinal);
        Assert.StartsWith("Line has no [Key] property", none.Message, StringComparison.Ordinal);
        Assert.Equal(1, (await LineOrm.GetAsync(db, order, "S1"))!.Qty);
    }

    [SkippableFact(DisplayName = "ORML-264 a composite key that names every key part but repeats one refuses update and delete (QA mutant R2)")]
    public async Task A_repeat_that_names_every_key_touches_nothing()
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "R1", Qty = 1 });
        var descriptor = EntityDescriptor.Of("Line", "it_lines", true)
            .Property("Code", "code", ColumnType.Text, false, true)
            .Property("OrderId", "order_id", ColumnType.Uuid, false, true)
            .Property("Qty", "qty", ColumnType.Int32, false, false)
            .CompositeKey("OrderId", "Code", "OrderId");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.UpdateAsync(db, descriptor, ["R1", order, 9]));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.DeleteEntityAsync(db, descriptor, [order, "R1", order]));

        Assert.Equal(1, (await LineOrm.GetAsync(db, order, "R1"))!.Qty);
    }
}

public sealed class SqliteKeyDeclarationEveryPathTests(SqliteEngine engine)
    : KeyDeclarationEveryPathEngineTests<SqliteEngine>(engine);

public sealed class PostgresKeyDeclarationEveryPathTests(PostgresEngine engine)
    : KeyDeclarationEveryPathEngineTests<PostgresEngine>(engine);
