using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-253 (fresh §803 pass 3 P3-F1) on a real engine: a descriptor whose composite key is not every key property
/// exactly once refuses update and delete before any SQL, so no row sharing part of the key is touched.
/// </summary>
public abstract class CompositeKeyDeclarationEngineTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    // The it_lines table, described by hand: OrderId and Code are its key.
    private static EntityDescriptor Lines(params string[] order) => EntityDescriptor.Of("Line", "it_lines", true)
        .Property("Code", "code", ColumnType.Text, false, true)
        .Property("OrderId", "order_id", ColumnType.Uuid, false, true)
        .Property("Qty", "qty", ColumnType.Int32, false, false)
        .CompositeKey(order);

    [SkippableTheory(DisplayName = "AC-119-01 an unknown, repeated or missing composite key part refuses update and delete: the rows sharing a part stay")]
    [InlineData("OrderId,Missing")]
    [InlineData("OrderId,OrderId")]
    [InlineData("OrderId")]
    public async Task An_incomplete_declaration_touches_nothing(string declared)
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "K1", Qty = 1 });
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "K2", Qty = 2 });
        var descriptor = Lines(declared.Split(','));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.UpdateAsync(db, descriptor, ["K1", order, 9]));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OrmExec.DeleteEntityAsync(db, descriptor, [order, "K1"]));

        Assert.Equal(1, (await LineOrm.GetAsync(db, order, "K1"))!.Qty);
        Assert.Equal(2, (await LineOrm.GetAsync(db, order, "K2"))!.Qty);
    }

    [SkippableFact(DisplayName = "AC-119-01 a complete composite key declared by hand addresses exactly one row")]
    public async Task A_complete_declaration_addresses_one_row()
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "K3", Qty = 3 });
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "K4", Qty = 4 });

        Assert.Equal(1, await OrmExec.DeleteEntityAsync(db, Lines("OrderId", "Code"), [order, "K3"]));

        Assert.Null(await LineOrm.GetAsync(db, order, "K3"));
        Assert.Equal(4, (await LineOrm.GetAsync(db, order, "K4"))!.Qty);
    }
}

public sealed class SqliteCompositeKeyDeclarationTests(SqliteEngine engine)
    : CompositeKeyDeclarationEngineTests<SqliteEngine>(engine);

public sealed class PostgresCompositeKeyDeclarationTests(PostgresEngine engine)
    : CompositeKeyDeclarationEngineTests<PostgresEngine>(engine);
