using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.VersionedRows;

public sealed record PathItem(long Id, string Name, long Qty, DateTime? DeletedAt);

public sealed record PathDoc(Guid Id, Guid TenantId, string Title, DateTime? DeletedAt);

public abstract class VersionedPathsSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private static readonly EntityDescriptor ItemDescriptor = EntityDescriptor.Of(typeof(PathItem).FullName!, "path_items", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("Qty", "qty", ColumnType.Int64, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "path_item")
        .History(RowHistoryMode.Orm);

    private static readonly EntityDescriptor DocDescriptor = EntityDescriptor.Of(typeof(PathDoc).FullName!, "path_docs", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("TenantId", "tenant_id", ColumnType.Uuid, false, false)
        .Property("Title", "title", ColumnType.Text, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "path_doc")
        .Tenant("tenant_id")
        .History(RowHistoryMode.Orm);

    private OrmContext Db => database.Context;

    private Query<PathItem> Items() => new(Db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), r.GetString(r.GetOrdinal("name")),
        Convert.ToInt64(r.GetValue(r.GetOrdinal("qty"))), r.IsDBNull(r.GetOrdinal("deleted_at")) ? null : DateTime.UtcNow));

    private Query<PathDoc> Docs() => new(Db, r => new(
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
        await CreateAsync(ItemDescriptor, () => OrmMeta.Register<PathItem>(ItemDescriptor));
        await database.ExecuteAsync("INSERT INTO path_items (id, name, qty) VALUES (1, 'a', 10), (2, 'b', 20), (3, 'c', 30)");
        foreach (var id in new long[] { 1, 2, 3 })
        {
            await Items().Where(i => i.Id == id).Set(i => i.Qty, id * 100).UpdateAsync();
            await Items().Where(i => i.Id == id).Set(i => i.Qty, id * 1000).UpdateAsync();
        }
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private Task ApplyAsync(params Node[] operations) =>
        MigrationRunner.ApplyAsync(Db.DataSource, Db.Provider, operations);

    private static Node Everything => new Compare(CompareOp.Equal, new IntLit(1), new IntLit(1));

    [SkippableFact(DisplayName = "AC-37 a view over an Orm table shows the current version of each live row, not every stored version")]
    public async Task A_view_reads_the_current_versions_only()
    {
        database.RequireAvailable();
        await SeedItemsAsync();
        await database.ExecuteAsync("DROP VIEW IF EXISTS path_item_view");
        Assert.Equal(9, await ScalarAsync("SELECT count(*) FROM path_items"));

        await ApplyAsync(new CreateView("path_item_view", new Select(
            [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("qty")], new TableRef("path_items"))));

        Assert.Equal(3, await ScalarAsync("SELECT count(*) FROM path_item_view"));
        Assert.Equal(6000, await ScalarAsync("SELECT sum(qty) FROM path_item_view"));
        await Items().Where(i => i.Id == 1).DeleteAsync();
        Assert.Equal(2, await ScalarAsync("SELECT count(*) FROM path_item_view"));
        Assert.Equal(5000, await ScalarAsync("SELECT sum(qty) FROM path_item_view"));
        await database.ExecuteAsync("DROP VIEW path_item_view");
    }

    [SkippableFact(DisplayName = "AC-37 a migration data operation that updates, deletes or copies the rows of an Orm table is refused by name and changes nothing")]
    public async Task A_migration_data_operation_over_an_Orm_table_is_refused()
    {
        database.RequireAvailable();
        await SeedItemsAsync();
        await database.ExecuteAsync("DROP TABLE IF EXISTS path_copy");
        await database.ExecuteAsync("CREATE TABLE path_copy (id bigint NOT NULL, qty bigint NOT NULL)");
        Node[] operations =
        [
            new UpdateData("path_items", [new Assignment(new ColumnRef("qty"), new IntLit(0))], Everything),
            new DeleteDataWhere("path_items", Everything),
            new DeleteData("path_items", "id", [new IntLit(1)]),
            new InsertSelect("path_copy", [new ColumnRef("id"), new ColumnRef("qty")],
                new Select([new ColumnRef("id"), new ColumnRef("qty")], new TableRef("path_items"))),
        ];

        foreach (var operation in operations)
        {
            var refusal = await Assert.ThrowsAsync<RowHistoryModeException>(() => ApplyAsync(operation));
            Assert.Equal("path_items", refusal.Table);
        }

        Assert.Equal(9, await ScalarAsync("SELECT count(*) FROM path_items"));
        Assert.Equal(6000, await ScalarAsync("SELECT sum(qty) FROM path_items WHERE _cur = 1"));
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM path_copy"));
        await database.ExecuteAsync("DROP TABLE path_copy");
    }

    [SkippableFact(DisplayName = "AC-37 a migration data operation over a table that the model keeps as Orm but that carries no version columns yet still runs")]
    public async Task A_migration_data_operation_before_the_table_became_Orm_runs()
    {
        database.RequireAvailable();
        OrmMeta.Register<PathItem>(ItemDescriptor);
        await database.ExecuteAsync("DROP TABLE IF EXISTS path_items");
        await database.ExecuteAsync("CREATE TABLE path_items (id bigint NOT NULL, name text NOT NULL, qty bigint NOT NULL, deleted_at timestamp NULL)");
        await database.ExecuteAsync("INSERT INTO path_items (id, name, qty) VALUES (1, 'a', 5), (2, 'b', 6)");

        await ApplyAsync(new UpdateData("path_items", [new Assignment(new ColumnRef("qty"), new IntLit(0))], Everything));
        await ApplyAsync(new DeleteData("path_items", "id", [new IntLit(2)]));

        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM path_items"));
        Assert.Equal(0, await ScalarAsync("SELECT sum(qty) FROM path_items"));
        await database.ExecuteAsync("DROP TABLE path_items");
    }

    [SkippableFact(DisplayName = "AC-37 a table read by name returns the current version of each row and none of the hidden version columns")]
    public async Task A_table_read_projects_the_hidden_columns_away()
    {
        database.RequireAvailable();
        await SeedItemsAsync();

        var buffered = await Db.ReadTableAsync("path_items", new TableReadOptions { OrderBy = [new TableOrder("id")] });
        var streamed = new List<TableRow>();
        await foreach (var row in Db.StreamTableAsync("path_items", new TableReadOptions { OrderBy = [new TableOrder("id")] }))
            streamed.Add(row);

        Assert.Equal(["id", "name", "qty", "deleted_at"], buffered.Schema.Columns.Select(c => c.Name));
        Assert.Equal(3, buffered.Rows.Count);
        Assert.Equal(["id", "name", "qty", "deleted_at"], streamed[0].Schema.Columns.Select(c => c.Name));
        Assert.Equal([1000L, 2000L, 3000L], streamed.Select(r => Convert.ToInt64(r[2])));
        Assert.All(buffered.Rows, r => Assert.Equal(4, r.Count));
    }

    [SkippableFact(DisplayName = "AC-37 an upsert that updates a row of an Orm table is refused by name and writes nothing")]
    public async Task An_upsert_that_updates_an_Orm_row_is_refused()
    {
        database.RequireAvailable();
        await SeedItemsAsync();
        var row = new Row<PathItem>().With(i => i.Id, 1L).With(i => i.Name, "z").With(i => i.Qty, 5L);

        var refusal = await Assert.ThrowsAsync<RowHistoryModeException>(() =>
            Items().UpsertAsync(row, [i => i.Id], OnConflict.DoUpdate, [UpsertSet<PathItem>.Inserted(i => i.Qty)]));

        Assert.Equal("path_items", refusal.Table);
        Assert.Equal(9, await ScalarAsync("SELECT count(*) FROM path_items"));
        Assert.Equal(1000, await ScalarAsync("SELECT qty FROM path_items WHERE id = 1 AND _cur = 1"));
    }

    [SkippableFact(DisplayName = "AC-37 a purge by keys and a purge by predicate both return the keys purged and remove every version")]
    public async Task A_purge_returns_keys_by_ids_and_by_predicate()
    {
        database.RequireAvailable();
        await CreateAsync(DocDescriptor, () => OrmMeta.Register<PathDoc>(DocDescriptor));
        var tenant = Guid.NewGuid();
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var id in ids)
        {
            await database.ExecuteAsync($"INSERT INTO path_docs (id, tenant_id, title) VALUES ('{id}', '{tenant}', 't')");
            await Docs().Where(d => d.Id == id).Set(d => d.Title, "u").UpdateAsync();
            await Docs().Where(d => d.Id == id).Set(d => d.Title, "v").UpdateAsync();
        }
        Assert.Equal(12, await ScalarAsync("SELECT count(*) FROM path_docs"));

        var third = ids[2];
        var fourth = ids[3];
        var byKeys = await Docs().PurgeAsync([ids[0], ids[1]], tenant);
        var byPredicate = await Docs().Where(d => d.Id == third || d.Id == fourth).PurgeAsync();

        Assert.Equal(2, byKeys);
        Assert.Equal(2, byPredicate);
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM path_docs"));
    }
}

public sealed class SqliteVersionedPathsTests(SqliteDatabase database)
    : VersionedPathsSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresVersionedPathsTests(PostgresDatabase database)
    : VersionedPathsSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
