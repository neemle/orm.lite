using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.VersionedRows;

public sealed record VerNote(long Id, string Name, DateTime? DeletedAt);

public sealed record VerDoc(Guid Id, Guid TenantId, string Title, DateTime? DeletedAt);

public sealed record VerNode(long Id, long? ParentId, string Name, DateTime? DeletedAt);

public sealed record VerCounter(long Id, long N, DateTime? DeletedAt);

public sealed record VerLine(long OrderId, long LineNo, long Qty, DateTime? DeletedAt);

public sealed record VerStamp(long Id, string Name, long Version, DateTime? DeletedAt);

public abstract class VersionedRowsSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private static readonly EntityDescriptor Descriptor = EntityDescriptor.Of(typeof(VerNote).FullName!, "ver_notes", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "ver_note")
        .History(RowHistoryMode.Orm);

    private static readonly EntityDescriptor DocDescriptor = EntityDescriptor.Of(typeof(VerDoc).FullName!, "ver_docs", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("TenantId", "tenant_id", ColumnType.Uuid, false, false)
        .Property("Title", "title", ColumnType.Text, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "ver_doc")
        .Tenant("tenant_id")
        .Index("ver_docs_live_title", true, true, "tenant_id", "title")
        .History(RowHistoryMode.Orm);

    private static readonly EntityDescriptor NodeDescriptor = EntityDescriptor.Of(typeof(VerNode).FullName!, "ver_nodes", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "ver_node")
        .History(RowHistoryMode.Orm);

    private static readonly EntityDescriptor CounterDescriptor = EntityDescriptor.Of(typeof(VerCounter).FullName!, "ver_counters", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("N", "n", ColumnType.Int64, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "ver_counter")
        .History(RowHistoryMode.Orm);

    private static readonly EntityDescriptor LineDescriptor = EntityDescriptor.Of(typeof(VerLine).FullName!, "ver_lines", true)
        .Property("OrderId", "order_id", ColumnType.Int64, false, true)
        .Property("LineNo", "line_no", ColumnType.Int64, false, true)
        .Property("Qty", "qty", ColumnType.Int64, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .CompositeKey("OrderId", "LineNo")
        .SoftDelete("DeletedAt", "deleted_at", "ver_line")
        .History(RowHistoryMode.Orm);

    private static readonly EntityDescriptor StampDescriptor = EntityDescriptor.Of(typeof(VerStamp).FullName!, "ver_stamps", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("Version", "version", ColumnType.Int64, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .RowVersion("Version")
        .SoftDelete("DeletedAt", "deleted_at", "ver_stamp")
        .History(RowHistoryMode.Orm);

    protected OrmContext Db => database.Context;

    protected void RequireAvailable() => database.RequireAvailable();

    private static DateTime? Deleted(System.Data.Common.DbDataReader r, string column) =>
        r.IsDBNull(r.GetOrdinal(column)) ? null : DateTime.UtcNow;

    private Query<VerDoc> Docs() => new(Db, r => new(
        r.GetGuid(r.GetOrdinal("id")), r.GetGuid(r.GetOrdinal("tenant_id")), r.GetString(r.GetOrdinal("title")), Deleted(r, "deleted_at")));

    private Query<VerNode> Nodes() => new(Db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))),
        r.IsDBNull(r.GetOrdinal("parent_id")) ? null : Convert.ToInt64(r.GetValue(r.GetOrdinal("parent_id"))),
        r.GetString(r.GetOrdinal("name")), Deleted(r, "deleted_at")));

    protected Query<VerCounter> Counters() => new(Db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), Convert.ToInt64(r.GetValue(r.GetOrdinal("n"))), Deleted(r, "deleted_at")));

    private Query<VerLine> Lines() => new(Db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("order_id"))), Convert.ToInt64(r.GetValue(r.GetOrdinal("line_no"))),
        Convert.ToInt64(r.GetValue(r.GetOrdinal("qty"))), Deleted(r, "deleted_at")));

    private static VerStamp Stamp(System.Data.Common.DbDataReader r) => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), r.GetString(r.GetOrdinal("name")),
        Convert.ToInt64(r.GetValue(r.GetOrdinal("version"))), Deleted(r, "deleted_at"));

    private static object?[] StampRow(VerStamp e) => [e.Id, e.Name, e.Version, e.DeletedAt];

    private async Task CreateTableAsync(EntityDescriptor descriptor, Action register)
    {
        register();
        await database.ExecuteAsync("DROP TABLE IF EXISTS " + descriptor.Table);
        foreach (var node in EntityStatements.CreateTables(descriptor).Concat(EntityStatements.CreateIndexes(descriptor)))
            await database.ExecuteAsync(StatementCompiler.Compile(node, Db.Provider, StatementKind.Ddl).Text);
    }

    protected async Task CreateCountersAsync()
    {
        await CreateTableAsync(CounterDescriptor, () => OrmMeta.Register<VerCounter>(CounterDescriptor));
        await database.ExecuteAsync("INSERT INTO ver_counters (id, n) VALUES (1, 0)");
    }

    protected async Task<long> CountAsync(string table, string where)
    {
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM " + table + " WHERE " + where;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private Query<VerNote> Notes() => new(Db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), r.GetString(r.GetOrdinal("name")),
        r.IsDBNull(r.GetOrdinal("deleted_at")) ? null : DateTime.UtcNow));

    private async Task CreateAsync()
    {
        OrmMeta.Register<VerNote>(Descriptor);
        await database.ExecuteAsync("DROP TABLE IF EXISTS ver_notes");
        foreach (var node in EntityStatements.CreateTables(Descriptor))
            await database.ExecuteAsync(StatementCompiler.Compile(node, Db.Provider, StatementKind.Ddl).Text);
        await database.ExecuteAsync("INSERT INTO ver_notes (id, name) VALUES (1, 'a'), (2, 'x')");
    }

    private async Task<long> CountAsync(string where)
    {
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM ver_notes WHERE " + where;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    [SkippableFact]
    public async Task A_write_flips_the_old_version_and_inserts_the_new_one_and_reads_see_the_current_row()
    {
        database.RequireAvailable();
        await CreateAsync();

        var changed = await Notes().Where(n => n.Id == 1).Set(n => n.Name, "b").UpdateAsync();

        Assert.Equal(1, changed);
        Assert.Equal(2, await CountAsync("id = 1"));
        Assert.Equal(1, await CountAsync("id = 1 AND _cur = 1 AND _ver = 2 AND name = 'b'"));
        Assert.Equal(1, await CountAsync("id = 1 AND _cur IS NULL AND _ver = 1 AND name = 'a'"));
        Assert.Equal(["b"], (await Notes().Where(n => n.Id == 1).ToListAsync()).Select(n => n.Name));
        Assert.Equal(["a", "b"], (await Notes().Where(n => n.Id == 1).IncludingVersions().OrderBy(n => n.Name).ToListAsync())
            .Select(n => n.Name));
        Assert.Equal(["x"], (await Notes().Where(n => n.Id == 2).ToListAsync()).Select(n => n.Name));
    }

    [SkippableFact]
    public async Task A_soft_delete_is_a_new_version_and_a_purge_removes_every_version_of_the_key()
    {
        database.RequireAvailable();
        await CreateAsync();
        await Notes().Where(n => n.Id == 1).Set(n => n.Name, "b").UpdateAsync();

        Assert.Equal(1, await Notes().Where(n => n.Id == 1).DeleteAsync());

        Assert.Equal(3, await CountAsync("id = 1"));
        Assert.Empty(await Notes().Where(n => n.Id == 1).ToListAsync());
        Assert.Single(await Notes().Where(n => n.Id == 1).IncludingDeleted().ToListAsync());
        Assert.Equal(3, (await Notes().Where(n => n.Id == 1).IncludingDeleted().IncludingVersions().ToListAsync()).Count);

        Assert.Equal(1, await Notes().Where(n => n.Id == 1).PurgeAsync());
        Assert.Equal(0, await CountAsync("id = 1"));
        Assert.Equal(1, await CountAsync("id = 2"));
    }

    [SkippableFact]
    public async Task The_database_refuses_a_second_current_version_of_one_key()
    {
        database.RequireAvailable();
        await CreateAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => database.ExecuteAsync("INSERT INTO ver_notes (id, name, _ver) VALUES (1, 'dup', 2)"));
    }

    [SkippableFact]
    public async Task A_write_that_matches_nothing_writes_nothing()
    {
        database.RequireAvailable();
        await CreateAsync();

        Assert.Equal(0, await Notes().Where(n => n.Id == 99).Set(n => n.Name, "z").UpdateAsync());
        Assert.Equal(2, await CountAsync("1 = 1"));
    }

    private async Task CreateDocsAsync()
    {
        await CreateTableAsync(DocDescriptor, () => OrmMeta.Register<VerDoc>(DocDescriptor));
    }

    private Task SeedDocAsync(Guid id, Guid tenant, string title) =>
        database.ExecuteAsync($"INSERT INTO ver_docs (id, tenant_id, title) VALUES ('{id}', '{tenant}', '{title}')");

    [SkippableFact(DisplayName = "AC-37 a restore writes a new version that copies the deleted one with the soft column cleared")]
    public async Task A_restore_is_a_new_version()
    {
        database.RequireAvailable();
        await CreateDocsAsync();
        var tenant = Guid.NewGuid();
        var id = Guid.NewGuid();
        await SeedDocAsync(id, tenant, "a");
        Assert.Equal(1, await Docs().Where(d => d.Id == id).DeleteAsync());
        Assert.Empty(await Docs().Where(d => d.Id == id).ToListAsync());

        var restored = await Docs().RestoreAsync([id], tenant);

        Assert.Equal(1, restored);
        Assert.Equal(3, await CountAsync("ver_docs", $"id = '{id}'"));
        Assert.Equal(1, await CountAsync("ver_docs", $"id = '{id}' AND _cur = 1 AND _ver = 3 AND deleted_at IS NULL"));
        Assert.Equal(1, await CountAsync("ver_docs", $"id = '{id}' AND _cur IS NULL AND _ver = 2 AND deleted_at IS NOT NULL"));
        Assert.Equal("a", Assert.Single(await Docs().Where(d => d.Id == id).ToListAsync()).Title);
    }

    [SkippableFact(DisplayName = "AC-37 a restore finds nothing to restore for a live row, a row of another tenant or a missing key, and writes nothing")]
    public async Task A_restore_that_matches_nothing_writes_nothing()
    {
        database.RequireAvailable();
        await CreateDocsAsync();
        var tenant = Guid.NewGuid();
        var live = Guid.NewGuid();
        var gone = Guid.NewGuid();
        await SeedDocAsync(live, tenant, "live");
        await SeedDocAsync(gone, tenant, "gone");
        await Docs().Where(d => d.Id == gone).DeleteAsync();

        Assert.Equal(0, await Docs().RestoreAsync([live], tenant));
        Assert.Equal(0, await Docs().RestoreAsync([gone], Guid.NewGuid()));
        Assert.Equal(0, await Docs().RestoreAsync([Guid.NewGuid()], tenant));

        Assert.Equal(1, await CountAsync("ver_docs", $"id = '{live}'"));
        Assert.Equal(2, await CountAsync("ver_docs", $"id = '{gone}'"));
    }

    [SkippableFact(DisplayName = "AC-37 a restore into a live twin is refused by the live-only index and gives the flip back")]
    public async Task A_restore_into_a_live_twin_is_refused_and_leaves_the_row_as_it_was()
    {
        database.RequireAvailable();
        await CreateDocsAsync();
        var tenant = Guid.NewGuid();
        var first = Guid.NewGuid();
        await SeedDocAsync(first, tenant, "twin");
        await Docs().Where(d => d.Id == first).DeleteAsync();
        await SeedDocAsync(Guid.NewGuid(), tenant, "twin");

        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => Docs().RestoreAsync([first], tenant));

        Assert.Equal(2, await CountAsync("ver_docs", $"id = '{first}'"));
        Assert.Equal(1, await CountAsync("ver_docs", $"id = '{first}' AND _cur = 1 AND deleted_at IS NOT NULL"));
    }

    [SkippableFact(DisplayName = "AC-37 a failed write inside a unit of work that the caller swallows leaves the key with its current version")]
    public async Task A_swallowed_failure_in_a_unit_keeps_the_current_version()
    {
        database.RequireAvailable();
        await CreateDocsAsync();
        var tenant = Guid.NewGuid();
        var first = Guid.NewGuid();
        var other = Guid.NewGuid();
        await SeedDocAsync(first, tenant, "twin");
        await Docs().Where(d => d.Id == first).DeleteAsync();
        await SeedDocAsync(Guid.NewGuid(), tenant, "twin");
        await SeedDocAsync(other, tenant, "other");

        await using (var unit = await UnitOfWork.BeginAsync(Db))
        {
            await Docs().On(unit).Where(d => d.Id == other).Set(d => d.Title, "renamed").UpdateAsync();
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => Docs().On(unit).RestoreAsync([first], tenant));
            await unit.CommitAsync();
        }

        Assert.Equal(1, await CountAsync("ver_docs", $"id = '{first}' AND _cur = 1 AND deleted_at IS NOT NULL"));
        Assert.Equal(2, await CountAsync("ver_docs", $"id = '{first}'"));
        Assert.Equal(1, await CountAsync("ver_docs", $"id = '{other}' AND _cur = 1 AND _ver = 2 AND title = 'renamed'"));
    }

    [SkippableFact(DisplayName = "AC-37 a write inside a unit of work is one version, and a rolled back unit leaves none")]
    public async Task A_unit_of_work_writes_versions_in_its_own_transaction()
    {
        database.RequireAvailable();
        await CreateAsync();

        await using (var unit = await UnitOfWork.BeginAsync(Db))
        {
            await Notes().On(unit).Where(n => n.Id == 1).Set(n => n.Name, "b").UpdateAsync();
            await Notes().On(unit).Where(n => n.Id == 2).DeleteAsync();
            await unit.CommitAsync();
        }
        Assert.Equal(1, await CountAsync("id = 1 AND _cur = 1 AND _ver = 2 AND name = 'b'"));
        Assert.Equal(1, await CountAsync("id = 2 AND _cur = 1 AND _ver = 2 AND deleted_at IS NOT NULL"));

        await using (var unit = await UnitOfWork.BeginAsync(Db))
        {
            await Notes().On(unit).Where(n => n.Id == 1).Set(n => n.Name, "c").UpdateAsync();
        }
        Assert.Equal(1, await CountAsync("id = 1 AND _cur = 1 AND _ver = 2 AND name = 'b'"));
        Assert.Equal(2, await CountAsync("id = 1"));
    }

    [SkippableFact(DisplayName = "AC-37 a write over more rows than one statement binds is flipped and inserted in chunks inside one transaction")]
    public async Task A_large_write_is_chunked()
    {
        database.RequireAvailable();
        await CreateCountersAsync();
        await database.ExecuteAsync("INSERT INTO ver_counters (id, n) VALUES " + string.Join(", ", Enumerable.Range(2, 1199).Select(i => $"({i}, 0)")));

        Assert.Equal(1200, await Counters().Where(c => c.N == 0).Set(c => c.N, 1L).UpdateAsync());

        Assert.Equal(2400, await CountAsync("ver_counters", "1 = 1"));
        Assert.Equal(1200, await CountAsync("ver_counters", "_cur = 1 AND _ver = 2 AND n = 1"));
        Assert.Equal(1200, await CountAsync("ver_counters", "_cur IS NULL AND _ver = 1 AND n = 0"));
    }

    private async Task CreateNodesAsync()
    {
        await CreateTableAsync(NodeDescriptor, () => OrmMeta.Register<VerNode>(NodeDescriptor));
        await database.ExecuteAsync(
            "INSERT INTO ver_nodes (id, parent_id, name) VALUES (1, NULL, 'root'), (2, 1, 'two'), (3, 1, 'three'), (4, 2, 'four')");
    }

    [SkippableFact(DisplayName = "AC-34 a walk of a hierarchy follows the parent links of the current versions and lists a row once")]
    public async Task A_hierarchy_walk_ignores_superseded_versions()
    {
        database.RequireAvailable();
        await CreateNodesAsync();
        await Nodes().Where(n => n.Id == 4).Set(n => n.ParentId, 3L).UpdateAsync();

        Assert.Equal([2L, 3, 4], (await Nodes().DescendantsAsync(n => n.ParentId, 1L)).Select(n => n.Id));
        Assert.Empty(await Nodes().DescendantsAsync(n => n.ParentId, 2L));
        Assert.Equal([3L, 1], (await Nodes().AncestorsAsync(n => n.ParentId, 4L)).Select(n => n.Id));
    }

    [SkippableFact(DisplayName = "AC-34 a walk still crosses a soft-deleted row and IncludingDeleted returns it")]
    public async Task A_hierarchy_walk_crosses_a_soft_deleted_version()
    {
        database.RequireAvailable();
        await CreateNodesAsync();
        await Nodes().Where(n => n.Id == 2).DeleteAsync();

        Assert.Equal([3L, 4], (await Nodes().DescendantsAsync(n => n.ParentId, 1L)).Select(n => n.Id));
        Assert.Equal([2L, 3, 4], (await Nodes().IncludingDeleted().DescendantsAsync(n => n.ParentId, 1L)).Select(n => n.Id));
        Assert.Equal([2L, 1], (await Nodes().IncludingDeleted().AncestorsAsync(n => n.ParentId, 4L)).Select(n => n.Id));
    }

    [SkippableFact(DisplayName = "AC-35 an ordinary read of a versioned entity hands the reader its model columns and no hidden one")]
    public async Task A_read_hides_the_version_columns()
    {
        database.RequireAvailable();
        await CreateAsync();
        var seen = new List<string[]>();
        var query = new Query<VerNote>(Db, r =>
        {
            seen.Add(Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToArray());
            return new(Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), r.GetString(r.GetOrdinal("name")), null);
        });

        await query.Where(n => n.Id == 1).ToListAsync();
        await query.FirstOrDefaultAsync();

        Assert.NotEmpty(seen);
        Assert.All(seen, columns => Assert.Equal(["id", "name", "deleted_at"], columns));
    }

    [SkippableFact(DisplayName = "AC-39 a typed statement that changes a versioned table is refused by name, and a typed read sees the current version")]
    public async Task A_typed_statement_cannot_change_a_versioned_table_in_place()
    {
        database.RequireAvailable();
        await CreateAsync();
        await Notes().Where(n => n.Id == 1).Set(n => n.Name, "b").UpdateAsync();
        var where = new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new IntLit(1))]);

        var refused = await Assert.ThrowsAsync<RowHistoryModeException>(() => Db.ExecuteAsync(
            new Update(new TableRef("ver_notes"), [new Assignment(new ColumnRef("name"), new StringLit("typed"))], where)));
        await Assert.ThrowsAsync<RowHistoryModeException>(() => Db.ExecuteAsync(new Delete(new TableRef("ver_notes"), where)));

        Assert.Equal("ver_notes", refused.Table);
        Assert.Equal(2, await CountAsync("id = 1"));
        Assert.Equal(1, await CountAsync("id = 1 AND name = 'b' AND _cur = 1"));
        Assert.Equal(["b"], await Db.RowsAsync(
            new Select([new ColumnRef("name")], new TableRef("ver_notes"), where), r => r.GetString(0)));
    }

    [SkippableFact(DisplayName = "AC-36 a restore, an UPDATE with RETURNING and an upsert of a versioned entity are refused or write nothing")]
    public async Task Returning_and_upsert_of_a_versioned_entity_write_no_version()
    {
        database.RequireAvailable();
        await CreateAsync();

        await Assert.ThrowsAsync<NotSupportedException>(() => Notes().Where(n => n.Id == 1).Set(n => n.Name, "r")
            .UpdateReturningAsync([n => n.Id]));
        await Assert.ThrowsAnyAsync<Exception>(() => Notes().UpsertAsync(
            new Row<VerNote>().With(n => n.Id, 1L).With(n => n.Name, "u"), [n => n.Id], OnConflict.DoNothing));

        Assert.Equal(1, await CountAsync("id = 1"));
        Assert.Equal(1, await CountAsync("id = 1 AND name = 'a'"));
    }

    private async Task CreateLinesAsync()
    {
        await CreateTableAsync(LineDescriptor, () => OrmMeta.Register<VerLine>(LineDescriptor));
        await database.ExecuteAsync("INSERT INTO ver_lines (order_id, line_no, qty) VALUES (1, 1, 5), (1, 2, 6), (2, 1, 7)");
    }

    [SkippableFact(DisplayName = "AC-37 a composite key is flipped and inserted pair by pair, soft-deleted and purged")]
    public async Task A_composite_key_writes_versions()
    {
        database.RequireAvailable();
        await CreateLinesAsync();

        Assert.Equal(2, await Lines().Where(l => l.OrderId == 1).Set(l => l.Qty, 9L).UpdateAsync());
        Assert.Equal(1, await Lines().Where(l => l.OrderId == 2).DeleteAsync());

        Assert.Equal(2, await CountAsync("ver_lines", "order_id = 1 AND qty = 9 AND _cur = 1 AND _ver = 2"));
        Assert.Equal(2, await CountAsync("ver_lines", "order_id = 1 AND _cur IS NULL AND _ver = 1"));
        Assert.Equal(1, await CountAsync("ver_lines", "order_id = 2 AND _cur = 1 AND _ver = 2 AND deleted_at IS NOT NULL"));
        Assert.Equal([9L, 9], (await Lines().Where(l => l.OrderId == 1).OrderBy(l => l.LineNo).ToListAsync()).Select(l => l.Qty));
        Assert.Equal(2, await Lines().Where(l => l.OrderId == 1).PurgeAsync());
        Assert.Equal(0, await CountAsync("ver_lines", "order_id = 1"));
        Assert.Equal(2, await CountAsync("ver_lines", "order_id = 2"));
    }

    [SkippableFact(DisplayName = "AC-37 the row forms of OrmExec update and delete a versioned entity as versions, on their own connection and inside a unit of work")]
    public async Task The_row_forms_write_versions()
    {
        database.RequireAvailable();
        await CreateAsync();

        await OrmExec.UpdateAsync(Db, Descriptor, [1L, "b", null]);
        Assert.Equal(1, await OrmExec.DeleteAsync(Db, Descriptor, 2L));
        await using (var unit = await UnitOfWork.BeginAsync(Db))
        {
            await OrmExec.UpdateAsync(Db, unit.Connection, Descriptor, [1L, "c", null]);
            await OrmExec.DeleteAsync(Db, unit.Connection, Descriptor, 1L);
            await unit.CommitAsync();
        }

        Assert.Equal(1, await CountAsync("id = 1 AND _cur = 1 AND _ver = 4 AND name = 'c' AND deleted_at IS NOT NULL"));
        Assert.Equal(3, await CountAsync("id = 1 AND _cur IS NULL"));
        Assert.Equal(1, await CountAsync("id = 2 AND _cur = 1 AND _ver = 2 AND deleted_at IS NOT NULL"));
        Assert.Equal(1, await CountAsync("id = 2 AND _cur IS NULL AND _ver = 1"));
    }

    [SkippableFact(DisplayName = "AC-36 a schema with a foreign key and a versioned entity is refused by name from its baseline and its migrations")]
    public async Task A_foreign_key_beside_a_versioned_entity_is_refused_by_name()
    {
        database.RequireAvailable();
        await CreateDocsAsync();
        var child = EntityDescriptor.Of(typeof(VerNote).FullName + "Child", "ver_children", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("ParentId", "parent_id", ColumnType.Uuid, false, false)
            .ForeignKey(new ForeignKeyDescriptor("fk_ver_child_doc", "parent_id", new ForeignKeyTarget("ver_docs", "id"), ReferentialAction.Cascade));
        var schema = OrmSchema.Of("ver", DocDescriptor, child);

        var baseline = Assert.Throws<RowHistoryModeException>(() => schema.Baseline());
        var migrations = Assert.Throws<RowHistoryModeException>(() => schema.Contributions());

        Assert.Equal(("ver_docs", RowHistoryRefusal.NotAvailable), (baseline.Table, baseline.Reason));
        Assert.Equal(("ver_docs", RowHistoryRefusal.NotAvailable), (migrations.Table, migrations.Reason));
        Assert.Equal(0, await CountAsync("ver_docs", "1 = 1"));
    }

    private async Task CreateStampsAsync()
    {
        await CreateTableAsync(StampDescriptor, () => OrmMeta.Register<VerStamp>(StampDescriptor));
    }

    [SkippableFact(DisplayName = "AC-37 the generated entity insert, update, get and delete write versions and keep the optimistic row version")]
    public async Task The_entity_forms_write_versions()
    {
        database.RequireAvailable();
        await CreateStampsAsync();
        var entity = new VerStamp(1, "a", 1, null);
        long seen = 0;
        await OrmExec.InsertEntityAsync(Db, StampDescriptor, entity, StampRow, null, (_, v) => seen = v);
        Assert.Equal(1, seen);

        var updated = await OrmExec.UpdateEntityAsync(Db, StampDescriptor, entity with { Name = "b" }, StampRow, (_, v) => seen = v);

        Assert.Equal(1, updated);
        Assert.Equal(2, seen);
        Assert.Equal(1, await CountAsync("ver_stamps", "id = 1 AND _cur = 1 AND _ver = 2 AND name = 'b' AND version = 2"));
        Assert.Equal(1, await CountAsync("ver_stamps", "id = 1 AND _cur IS NULL AND _ver = 1 AND name = 'a' AND version = 1"));
        Assert.Equal("b", (await OrmExec.GetByKeyAsync(Db, StampDescriptor, [1L], Stamp))!.Name);

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => OrmExec.UpdateEntityAsync(
            Db, StampDescriptor, entity with { Name = "stale" }, StampRow, (_, v) => seen = v));
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => OrmExec.DeleteEntityAsync(Db, StampDescriptor, [1L], 1L));
        Assert.Equal(2, await CountAsync("ver_stamps", "id = 1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => OrmExec.DeleteAsync(Db, StampDescriptor, 1L));
        Assert.Equal(2, await CountAsync("ver_stamps", "id = 1"));

        Assert.Equal(1, await OrmExec.DeleteEntityAsync(Db, StampDescriptor, [1L], 2L));
        Assert.Equal(1, await CountAsync("ver_stamps", "id = 1 AND _cur = 1 AND _ver = 3 AND deleted_at IS NOT NULL"));
        Assert.Null(await OrmExec.GetByKeyAsync(Db, StampDescriptor, [1L], Stamp));
    }

    [SkippableFact(DisplayName = "AC-37 the entity update inside a unit of work writes its version on the unit's connection")]
    public async Task The_entity_update_joins_the_unit_of_work()
    {
        database.RequireAvailable();
        await CreateStampsAsync();
        var entity = new VerStamp(1, "a", 1, null);
        await OrmExec.InsertEntityAsync(Db, StampDescriptor, entity, StampRow, null, (_, _) => { });

        await using (var unit = await UnitOfWork.BeginAsync(Db))
        {
            await OrmExec.UpdateEntityAsync(Db, unit.Connection, StampDescriptor, entity with { Name = "u" }, StampRow, (_, _) => { });
            await OrmExec.DeleteEntityAsync(Db, unit.Connection, StampDescriptor, [1L], 2L);
            await unit.CommitAsync();
        }

        Assert.Equal(3, await CountAsync("ver_stamps", "id = 1"));
        Assert.Equal(1, await CountAsync("ver_stamps", "id = 1 AND _cur = 1 AND _ver = 3 AND name = 'u' AND deleted_at IS NOT NULL"));
    }
}

public sealed class SqliteVersionedRowsTests(SqliteDatabase database)
    : VersionedRowsSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresVersionedRowsTests(PostgresDatabase database)
    : VersionedRowsSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>
{
    [SkippableFact(DisplayName = "AC-37 concurrent compare-and-set writers lose exactly the steps they did not win: every win is one version and the counter equals the wins")]
    public async Task Concurrent_compare_and_set_loses_no_update()
    {
        RequireAvailable();
        await CreateCountersAsync();
        var wins = 0;
        var workers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (var step = 0; step < 40; step++)
            {
                var read = (await Counters().Where(c => c.Id == 1).ToListAsync()).Single().N;
                try
                {
                    if (await Counters().Where(c => c.Id == 1 && c.N == read).Set(c => c.N, read + 1).UpdateAsync() == 1)
                        Interlocked.Increment(ref wins);
                }
                catch (RowVersionConflictException)
                {
                }
            }
        }));

        await Task.WhenAll(workers);

        var final = (await Counters().Where(c => c.Id == 1).ToListAsync()).Single().N;
        Assert.True(wins > 0);
        Assert.Equal(wins, final);
        Assert.Equal(wins + 1, await CountAsync("ver_counters", "id = 1"));
    }
}
