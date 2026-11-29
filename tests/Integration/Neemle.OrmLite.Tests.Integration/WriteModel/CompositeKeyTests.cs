using System.Data.Common;
using System.Reflection;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>ORML-119 AC-119-01/02/03 on a real engine: the complete key addresses exactly one row.</summary>
public abstract class CompositeKeyTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    protected abstract string PrimaryKeyColumnsSql { get; }

    [SkippableFact(DisplayName = "AC-119-01 get, update and delete by the complete key touch only that row, not the siblings that share a part")]
    public async Task The_complete_key_addresses_one_row()
    {
        var db = Db;
        var order = Guid.NewGuid();
        var other = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "A", Qty = 1 });
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "B", Qty = 2 });
        await LineOrm.InsertAsync(db, new Line { OrderId = other, Code = "A", Qty = 3 });

        Assert.Equal(2, (await LineOrm.GetAsync(db, order, "B"))!.Qty);
        Assert.Equal(1, await LineOrm.UpdateAsync(db, new Line { OrderId = order, Code = "A", Qty = 10 }));
        Assert.Equal(1, await LineOrm.DeleteAsync(db, order, "B"));

        Assert.Equal(10, (await LineOrm.GetAsync(db, order, "A"))!.Qty);
        Assert.Null(await LineOrm.GetAsync(db, order, "B"));
        Assert.Equal(3, (await LineOrm.GetAsync(db, other, "A"))!.Qty);
    }

    [SkippableFact(DisplayName = "AC-119-03 a missing key: get returns null, update and delete return 0")]
    public async Task A_missing_key_is_absence()
    {
        var db = Db;
        var order = Guid.NewGuid();

        Assert.Null(await LineOrm.GetAsync(db, order, "X"));
        Assert.Equal(0, await LineOrm.UpdateAsync(db, new Line { OrderId = order, Code = "X", Qty = 1 }));
        Assert.Equal(0, await LineOrm.DeleteAsync(db, order, "X"));
    }

    [SkippableFact(DisplayName = "AC-119-01 the borrowed-connection overloads address the same row")]
    public async Task The_connection_overloads_work()
    {
        var db = Db;
        var order = Guid.NewGuid();
        await using var conn = await db.DataSource.OpenConnectionAsync();

        await LineOrm.InsertAsync(db, conn, new Line { OrderId = order, Code = "C", Qty = 4 });
        Assert.Equal(1, await LineOrm.UpdateAsync(db, conn, new Line { OrderId = order, Code = "C", Qty = 5 }));
        Assert.Equal(5, (await LineOrm.GetAsync(db, conn, order, "C"))!.Qty);
        Assert.Equal(1, await LineOrm.DeleteAsync(db, conn, order, "C"));
        Assert.Null(await LineOrm.GetAsync(db, conn, order, "C"));
    }

    [SkippableFact(DisplayName = "AC-119-01 a partial key is refused before any SQL: the rows sharing that part stay")]
    public async Task A_partial_key_deletes_nothing()
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "P1" });
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "P2" });

        await Assert.ThrowsAsync<ArgumentException>(() => OrmExec.DeleteEntityAsync<Line>(db, LineOrm.Descriptor, [order]));

        Assert.NotNull(await LineOrm.GetAsync(db, order, "P1"));
        Assert.NotNull(await LineOrm.GetAsync(db, order, "P2"));
    }

    [SkippableFact(DisplayName = "AC-119-02 a duplicate complete key fails with the driver's constraint error")]
    public async Task A_duplicate_key_is_the_drivers_error()
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "D" });

        await Assert.ThrowsAnyAsync<DbException>(() => LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "D" }));
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "E" });
    }

    [SkippableFact(DisplayName = "AC-119-02 every key part is NOT NULL in the table")]
    public async Task A_null_part_is_refused_by_the_table()
    {
        var db = Db;

        await Assert.ThrowsAnyAsync<DbException>(() => LineOrm.InsertAsync(db, new Line { OrderId = Guid.NewGuid(), Code = null! }));
    }

    [SkippableFact(DisplayName = "AC-119-02 the fresh baseline has ONE primary key over the parts in key order")]
    public async Task The_primary_key_is_ordered()
    {
        _ = Db;
        // The [Key(Order = n)] numbers the model carries at run time are the order the engine's catalog reports.
        var declared = typeof(Line).GetProperties()
            .Select(p => (Column: LineOrm.Descriptor.ColumnOf(p.Name), Key: p.GetCustomAttribute<KeyAttribute>()))
            .Where(p => p.Key is not null).OrderBy(p => p.Key!.Order).Select(p => p.Column);

        Assert.Equal("order_id,code", await Engine.TextAsync(PrimaryKeyColumnsSql));
        Assert.Equal("order_id,code", string.Join(",", declared));
    }

    [SkippableFact(DisplayName = "AC-119-02 a composite entity lives beside an ordinary foreign key pair in one baseline")]
    public async Task The_foreign_key_pair_still_works()
    {
        var db = Db;
        var parent = new Parent { Id = Guid.NewGuid() };
        await ParentOrm.InsertAsync(db, parent);
        await ChildOrm.InsertAsync(db, new Child { Id = Guid.NewGuid(), ParentId = parent.Id });

        await Assert.ThrowsAnyAsync<DbException>(() => ChildOrm.InsertAsync(db, new Child { Id = Guid.NewGuid(), ParentId = Guid.NewGuid() }));
    }
}

public sealed class SqliteCompositeKeyTests(SqliteEngine engine) : CompositeKeyTests<SqliteEngine>(engine)
{
    protected override string PrimaryKeyColumnsSql =>
        "SELECT group_concat(name, ',') FROM (SELECT name FROM pragma_table_info('it_lines') WHERE pk > 0 ORDER BY pk)";
}

public sealed class PostgresCompositeKeyTests(PostgresEngine engine) : CompositeKeyTests<PostgresEngine>(engine)
{
    protected override string PrimaryKeyColumnsSql =>
        "SELECT string_agg(a.attname, ',' ORDER BY array_position(i.indkey::int2[], a.attnum)) FROM pg_index i "
        + "JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = ANY(i.indkey) "
        + "WHERE i.indrelid = 'it_lines'::regclass AND i.indisprimary";
}
