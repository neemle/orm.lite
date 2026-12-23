using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.VersionedRows;

public sealed record ClosedItem(long Id, string Name, long Qty, DateTime? DeletedAt);

public sealed record ClosedDoc(Guid Id, Guid TenantId, string Title, DateTime? DeletedAt);

public abstract class VersionedFailClosedSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private static readonly EntityDescriptor ItemDescriptor = EntityDescriptor.Of(typeof(ClosedItem).FullName!, "closed_items", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("Qty", "qty", ColumnType.Int64, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "closed_item")
        .History(RowHistoryMode.Orm);

    private static readonly EntityDescriptor DocDescriptor = EntityDescriptor.Of(typeof(ClosedDoc).FullName!, "closed_docs", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("TenantId", "tenant_id", ColumnType.Uuid, false, false)
        .Property("Title", "title", ColumnType.Text, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "closed_doc")
        .Tenant("tenant_id")
        .History(RowHistoryMode.Orm);

    private OrmContext Db => database.Context;

    private bool Sqlite => Db.Provider.Id == "sqlite";

    private Query<ClosedItem> Items() => new(Db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), r.GetString(r.GetOrdinal("name")),
        Convert.ToInt64(r.GetValue(r.GetOrdinal("qty"))), r.IsDBNull(r.GetOrdinal("deleted_at")) ? null : DateTime.UtcNow));

    private Query<ClosedDoc> Docs() => new(Db, r => new(
        r.GetGuid(r.GetOrdinal("id")), r.GetGuid(r.GetOrdinal("tenant_id")), r.GetString(r.GetOrdinal("title")),
        r.IsDBNull(r.GetOrdinal("deleted_at")) ? null : DateTime.UtcNow));

    private async Task CreateAsync(EntityDescriptor descriptor, Action register)
    {
        register();
        await database.ExecuteAsync("DROP TABLE IF EXISTS " + descriptor.Table);
        foreach (var node in EntityStatements.CreateTables(descriptor).Concat(EntityStatements.CreateIndexes(descriptor)))
            await database.ExecuteAsync(StatementCompiler.Compile(node, Db.Provider, StatementKind.Ddl).Text);
    }

    private async Task SeedItemsAsync()
    {
        await database.ExecuteAsync("DROP VIEW IF EXISTS closed_item_view");
        await CreateAsync(ItemDescriptor, () => OrmMeta.Register<ClosedItem>(ItemDescriptor));
        await database.ExecuteAsync("INSERT INTO closed_items (id, name, qty) VALUES (1, 'a', 10), (2, 'b', 20), (3, 'c', 30)");
        foreach (var id in new long[] { 1, 2, 3 })
        {
            await Items().Where(i => i.Id == id).Set(i => i.Qty, id * 100).UpdateAsync();
            await Items().Where(i => i.Id == id).Set(i => i.Qty, id * 1000).UpdateAsync();
        }
        await database.ExecuteAsync("DROP TABLE IF EXISTS closed_copy");
        await database.ExecuteAsync("CREATE TABLE closed_copy (id bigint NOT NULL, qty bigint NOT NULL)");
        await database.ExecuteAsync("INSERT INTO closed_copy VALUES (1, 10), (2, 1000)");
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task UnchangedAsync()
    {
        Assert.Equal(9, await CountAsync("SELECT count(*) FROM closed_items"));
        Assert.Equal(6660, await CountAsync("SELECT sum(qty) FROM closed_items"));
        Assert.Equal(6000, await CountAsync("SELECT sum(qty) FROM closed_items WHERE _cur = 1 AND deleted_at IS NULL"));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM closed_copy"));
        Assert.Equal(1010, await CountAsync("SELECT sum(qty) FROM closed_copy"));
        Assert.Equal(3, await CountAsync("SELECT sum(id) FROM closed_copy"));
    }

    private Task ApplyAsync(params Node[] operations) =>
        MigrationRunner.ApplyAsync(Db.DataSource, Db.Provider, operations);

    private static Node Everything => new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1));

    private static Node First => new Compare(CompareOp.Equal, new ColumnRef("id"), new IntLit(1));

    private static Assignment Qty(long value) => new(new ColumnRef("qty"), new IntLit(value));

    private static Select Pairs(string table) => new([new ColumnRef("id"), new ColumnRef("qty")], new TableRef(table));

    private async Task RefusedAsync(Func<Task> act)
    {
        var refusal = await Assert.ThrowsAsync<RowHistoryModeException>(act);
        Assert.Equal("closed_items", refusal.Table);
        Assert.Equal(RowHistoryRefusal.NotAvailable, refusal.Reason);
    }

    [SkippableFact(DisplayName = "AC-37 the trash lists the current version of each deleted row only, so emptying it keeps a restored row")]
    public async Task The_trash_lists_current_rows_only()
    {
        database.RequireAvailable();
        await CreateAsync(DocDescriptor, () => OrmMeta.Register<ClosedDoc>(DocDescriptor));
        var tenant = Guid.NewGuid();
        var restored = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        await database.ExecuteAsync(
            $"INSERT INTO closed_docs (id, tenant_id, title) VALUES ('{restored}', '{tenant}', 'r'), ('{deleted}', '{tenant}', 'd')");
        Assert.True(OrmMeta.TryGetSoftEntry(typeof(ClosedDoc), out var entry));
        async Task<List<Guid>> TrashAsync() =>
            (await SoftTrashRead.ListAsync(Db, [entry!], tenant, new SoftTrashFilter(), 0, 50)).Rows.Select(r => r.Id).ToList();

        await Docs().Where(d => d.Id == restored).DeleteAsync();
        Assert.Equal([restored], await TrashAsync());
        await Docs().RestoreAsync([restored], tenant);
        Assert.Empty(await TrashAsync());

        await Docs().Where(d => d.Id == deleted).DeleteAsync();
        await Docs().RestoreAsync([deleted], tenant);
        await Docs().Where(d => d.Id == deleted).DeleteAsync();
        var listed = await TrashAsync();

        Assert.Equal([deleted], listed);
        Assert.Equal(1, await Docs().PurgeAsync(listed, tenant));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM closed_docs WHERE _cur = 1 AND deleted_at IS NULL"));
        Assert.Equal(3, await CountAsync("SELECT count(*) FROM closed_docs"));
    }

    [SkippableFact(DisplayName = "AC-39 a typed or hand-compiled delete of an Orm row by its key is refused by name and removes nothing")]
    public async Task A_delete_by_key_is_refused()
    {
        database.RequireAvailable();
        await SeedItemsAsync();
        var delete = new DeleteData("closed_items", "id", [new IntLit(1)]);

        await RefusedAsync(() => Db.ExecuteAsync(delete));
        await RefusedAsync(() => Task.FromResult(StatementCompiler.Compile(delete, Db.Provider, StatementKind.Write)));

        await UnchangedAsync();
    }

    [SkippableFact(DisplayName = "AC-39 a compiled write of an Orm row handed to ScalarAsync or RowsAsync is refused by name and writes nothing")]
    public async Task A_compiled_write_runs_only_as_a_write()
    {
        database.RequireAvailable();
        await SeedItemsAsync();
        Statement[] writes =
        [
            Items().Where(i => i.Id == 1).Set(i => i.Qty, 7L).CompileUpdate(),
            Items().Where(i => i.Id == 1).CompileDelete(),
            Items().Where(i => i.Qty == 1000L).CompilePurge(),
        ];

        foreach (var write in writes)
        {
            await RefusedAsync(() => Db.ScalarAsync<long?>(write));
            await RefusedAsync(() => Db.RowsAsync(write, r => 0));
            await using var unit = await UnitOfWork.BeginAsync(Db);
            await RefusedAsync(() => unit.ScalarAsync<long?>(write));
            await RefusedAsync(() => unit.RowsAsync(write, r => 0));
        }

        await UnchangedAsync();
        Assert.Equal(1, await Db.ExecuteAsync(writes[0]));
        Assert.Equal(10, await CountAsync("SELECT count(*) FROM closed_items"));
    }

    [SkippableFact(DisplayName = "AC-37 a migration operation that would rewrite, remove or copy versions is refused by name, whatever node carries it")]
    public async Task A_migration_operation_over_versions_is_refused()
    {
        database.RequireAvailable();
        await SeedItemsAsync();
        var stored = new Select([new ColumnRef("qty")], new TableRef("closed_items"));
        var joined = new Select(
            [new ColumnRef("id", new AliasRef("p")), new ColumnRef("qty", new AliasRef("i"))], new TableRef("closed_copy", "p"),
            Joins:
            [
                new InnerJoin(new TableRef("closed_items", "i"),
                    new Compare(CompareOp.Equal, new ColumnRef("id", new AliasRef("i")), new ColumnRef("id", new AliasRef("p")))),
            ]);
        Node[] operations =
        [
            new Update(new TableRef("closed_items"), [Qty(7)]),
            new Delete(new TableRef("closed_items"), new Where([First])),
            new Script([new UpdateData("closed_items", [Qty(0)], Everything)]),
            new Script(
            [
                new InsertData("closed_copy", [new ColumnRef("id"), new ColumnRef("qty")], [new DataRow([new IntLit(3), new IntLit(30)])]),
                new DeleteDataWhere("closed_items", Everything),
            ]),
            new InsertSelect("closed_items", [new ColumnRef("id"), new ColumnRef("qty")], Pairs("closed_copy"),
                new Conflict([new ColumnRef("id"), new ColumnRef("_cur")], null, new ConflictUpdate([Qty(1)]))),
            new InsertSelect("closed_copy", [new ColumnRef("id"), new ColumnRef("qty")], joined),
            new UpdateData("closed_copy", [new Assignment(new ColumnRef("id"), new IntLit(99))],
                new InSubquery(new ColumnRef("qty"), stored)),
            new DeleteDataWhere("closed_copy", new InSubquery(new ColumnRef("qty"), stored)),
        ];

        foreach (var operation in operations)
        {
            var refusal = await Record.ExceptionAsync(() => ApplyAsync(operation));
            Assert.True(refusal is RowHistoryModeException { Table: "closed_items" }, operation.Name + ": " + refusal?.Message);
            await UnchangedAsync();
        }
    }

    [SkippableFact(DisplayName = "AC-34 a bare table reference reads current versions only")]
    public async Task A_bare_table_reads_current_versions()
    {
        database.RequireAvailable();
        await SeedItemsAsync();

        var counted = await Db.ScalarAsync<long>(
            new Select([new Call(Fn.Count, [new Star()])], new TableRef("closed_items", Bare: true)));

        Assert.Equal(3, counted);
    }

    [SkippableFact(DisplayName = "AC-37 a table named in another letter case is the same Orm table where the engine says so, and is scoped or refused")]
    public async Task Another_letter_case_is_no_way_around()
    {
        database.RequireAvailable();
        await SeedItemsAsync();
        const string other = "CLOSED_ITEMS";
        var count = new Select([new Call(Fn.Count, [new Star()])], new TableRef(other));
        var view = new CreateView("closed_item_view", new Select([new ColumnRef("id")], new TableRef(other)));
        var update = new UpdateData(other, [Qty(0)], Everything);

        if (!Sqlite)
        {
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => Db.ScalarAsync<long>(count));
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => Db.ExecuteAsync(update));
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => ApplyAsync(update));
            await UnchangedAsync();
            return;
        }

        Assert.Equal(3, await Db.ScalarAsync<long>(count));
        var read = await Db.ReadTableAsync(other);
        Assert.Equal(["id", "name", "qty", "deleted_at"], read.Schema.Columns.Select(c => c.Name));
        Assert.Equal(3, read.Rows.Count);
        await ApplyAsync(view);
        Assert.Equal(3, await CountAsync("SELECT count(*) FROM closed_item_view"));
        await database.ExecuteAsync("DROP VIEW closed_item_view");
        await RefusedAsync(() => Db.ExecuteAsync(update));
        await RefusedAsync(() => ApplyAsync(update));
        await UnchangedAsync();
    }
}

public sealed class SqliteVersionedFailClosedTests(SqliteDatabase database)
    : VersionedFailClosedSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresVersionedFailClosedTests(PostgresDatabase database)
    : VersionedFailClosedSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
