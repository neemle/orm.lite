using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Scopes;

public sealed class VersionedWriteTests
{
    private static readonly Update Rename = new(
        new TableRef("scope_versioned"),
        [new Assignment(new ColumnRef("name"), new Param(0, "b"))],
        new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new Param(1, 1L))]));

    private static VersionedPlan PlanOf(string provider) =>
        VersionedWrite.Plan(
            ScopeModel.Provider(provider), "scope_versioned", ["id"], ["id", "name", "deleted_at"], Rename,
            VersionedWrite.NextOrdinal(Rename), QueryScope.None).Versioned!;

    private static DataTable Read(params (long Id, long Ver)[] rows) =>
        FakeDatabase.Rows(rows.Select(r => new (string, object?)[] { ("id", r.Id), ("_ver", r.Ver) }).ToArray());

    private static async Task<(StatementDatabase Database, Func<Task<int>> Run)> InCallersTransactionAsync(
        string provider, params object?[] answers)
    {
        var database = new StatementDatabase();
        foreach (var answer in answers) database.Answer(answer);
        var source = database.Source();
        var connection = await source.OpenConnectionAsync();
        var transaction = await connection.BeginTransactionAsync();
        var plan = PlanOf(provider);
        return (database, () => VersionedRunner.RunAsync(ScopeModel.Provider(provider), source, connection, transaction, false, plan));
    }

    [Theory(DisplayName = "AC-37 the read takes the key and the version of the current rows, and the flip is bound to both and to the current row")]
    [MemberData(nameof(Providers))]
    public void The_flip_names_the_version_that_was_read(string provider)
    {
        var plan = PlanOf(provider);
        var steps = plan.Then([[1L, 3L], [2L, 5L]]);

        Assert.Equal(
            "SELECT \"id\", \"_ver\" FROM \"scope_versioned\" WHERE \"id\" = @p1 AND \"deleted_at\" IS NULL AND \"_cur\" = 1",
            plan.Keys.Text);
        Assert.Equal(
            "UPDATE \"scope_versioned\" SET \"_cur\" = NULL WHERE ((\"id\" = @p2 AND \"_ver\" = @p3) OR (\"id\" = @p4 AND \"_ver\" = @p5)) AND \"_cur\" = 1",
            steps[0].Statement.Text);
        Assert.Equal([1L, 3L, 2L, 5L], steps[0].Statement.Parameters.Select(p => (long)p.Value!).ToArray());
        Assert.StartsWith("INSERT INTO \"scope_versioned\"", steps[1].Statement.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC-37 a write over more rows than one statement binds flips and inserts them in chunks of at most 500, each flip checked")]
    [MemberData(nameof(Providers))]
    public void A_large_write_is_chunked(string provider)
    {
        var found = Enumerable.Range(1, 1001).Select(i => new object?[] { (long)i, 1L }).ToArray();

        var steps = PlanOf(provider).Then(found);

        Assert.Equal([500, -1, 500, -1, 1, -1], steps.Select(s => s.Expect));
        Assert.All(steps.Where(s => s.Expect > 0), s => Assert.True(s.Statement.Parameters.Count <= 1000));
    }

    [Theory(DisplayName = "AC-37 a flip that finds fewer rows than were read throws RowVersionConflictException, writes no version and undoes to the savepoint")]
    [MemberData(nameof(Providers))]
    public async Task A_superseded_row_is_a_named_conflict(string provider)
    {
        var (database, run) = await InCallersTransactionAsync(provider, 1, Read((1, 3)), 0);

        var conflict = await Assert.ThrowsAsync<RowVersionConflictException>(run);

        Assert.Equal("scope_versioned", conflict.Table);
        Assert.Equal(
            ["SAVEPOINT orml_row_version", "READ", "FLIP", "ROLLBACK TO SAVEPOINT orml_row_version", "RELEASE SAVEPOINT orml_row_version"],
            Kinds(database));
        Assert.Equal(0, database.RolledBack);
    }

    [Theory(DisplayName = "AC-37 a savepoint that cannot be undone does not hide the failure of the insert")]
    [MemberData(nameof(Providers))]
    public async Task A_failing_undo_keeps_the_original_failure(string provider)
    {
        var (database, run) = await InCallersTransactionAsync(
            provider, 1, Read((1, 3)), 1, new InvalidOperationException("the insert failed"), new UndoFailure());

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(run);

        Assert.Equal("the insert failed", failure.Message);
        Assert.Equal(
            ["SAVEPOINT orml_row_version", "READ", "FLIP", "INSERT", "ROLLBACK TO SAVEPOINT orml_row_version"], Kinds(database));
    }

    [Fact(DisplayName = "AC-34 a graph binding of one history mode is not equivalent to a binding of the same entity in another mode")]
    public void A_graph_binding_differs_by_history_mode()
    {
        static EntityDescriptor Described(RowHistoryMode mode) => EntityDescriptor.Of(typeof(ScopeVersioned).FullName!, "scope_versioned", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "scope_versioned")
            .History(mode);
        static IGraphEntityBinding Bound(RowHistoryMode mode) => new GraphEntityBinding<ScopeVersioned>(
            Described(mode), static _ => default!, new GraphKeyBinding<ScopeVersioned, long>("id", r => r.Id));

        Assert.True(Bound(RowHistoryMode.Orm).Equivalent(Bound(RowHistoryMode.Orm)));
        Assert.False(Bound(RowHistoryMode.Orm).Equivalent(Bound(RowHistoryMode.Off)));
    }

    [Theory(DisplayName = "AC-37 a flip that finds only some of the rows read is a conflict too: no write is half done")]
    [MemberData(nameof(Providers))]
    public async Task A_partial_flip_is_a_named_conflict(string provider)
    {
        var (database, run) = await InCallersTransactionAsync(provider, 1, Read((1, 3), (2, 5)), 1);

        await Assert.ThrowsAsync<RowVersionConflictException>(run);

        Assert.DoesNotContain(database.Commands, c => c.Text.StartsWith("INSERT", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "AC-37 a failed insert inside the caller's transaction gives the flip back to the savepoint and the caller's transaction stays usable")]
    [MemberData(nameof(Providers))]
    public async Task A_failed_insert_restores_the_flip(string provider)
    {
        var (database, run) = await InCallersTransactionAsync(provider, 1, Read((1, 3)), 1, new InvalidOperationException("the insert failed"));

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(run);

        Assert.Equal("the insert failed", failure.Message);
        Assert.Equal(
            ["SAVEPOINT orml_row_version", "READ", "FLIP", "INSERT", "ROLLBACK TO SAVEPOINT orml_row_version", "RELEASE SAVEPOINT orml_row_version"],
            Kinds(database));
        Assert.Equal(0, database.RolledBack);
    }

    [Theory(DisplayName = "AC-37 a write that succeeds inside the caller's transaction releases its savepoint and counts the inserted rows")]
    [MemberData(nameof(Providers))]
    public async Task A_successful_write_releases_the_savepoint(string provider)
    {
        var (database, run) = await InCallersTransactionAsync(provider, 1, Read((1, 3)), 1, 1);

        Assert.Equal(1, await run());

        Assert.Equal(
            ["SAVEPOINT orml_row_version", "READ", "FLIP", "INSERT", "RELEASE SAVEPOINT orml_row_version"], Kinds(database));
    }

    [Theory(DisplayName = "AC-37 a write that matches no row writes nothing and still leaves no savepoint open")]
    [MemberData(nameof(Providers))]
    public async Task A_write_matching_nothing_releases_the_savepoint(string provider)
    {
        var (database, run) = await InCallersTransactionAsync(provider, 1, Read());

        Assert.Equal(0, await run());

        Assert.Equal(["SAVEPOINT orml_row_version", "READ", "RELEASE SAVEPOINT orml_row_version"], Kinds(database));
    }

    [Theory(DisplayName = "AC-37 a write that owns its transaction opens no savepoint and commits it")]
    [InlineData(nameof(PostgresProvider))]
    public async Task A_write_in_its_own_transaction_opens_no_savepoint(string provider)
    {
        var database = new StatementDatabase().Answer(Read((1, 3))).Answer(1).Answer(1);
        var plan = PlanOf(provider);

        var affected = await VersionedRunner.RunAsync(ScopeModel.Provider(provider), database.Source(), null, null, false, plan);

        Assert.Equal(1, affected);
        Assert.DoesNotContain(database.Commands, c => c.Text.Contains("SAVEPOINT", StringComparison.Ordinal));
        Assert.Equal(1, database.Committed);
    }

    [Theory(DisplayName = "AC-37 a restore of a versioned entity is the write pair over the deleted current row, not an UPDATE in place")]
    [MemberData(nameof(Providers))]
    public void A_restore_reads_the_deleted_current_rows_and_writes_a_version(string provider)
    {
        var id = Guid.NewGuid();
        var tenant = Guid.NewGuid();

        var statement = ScopeModel.Query<ScopeDoc>(provider).CompileRestore([id], tenant);

        var plan = Assert.IsType<VersionedPlan>(statement.Versioned);
        Assert.StartsWith("SELECT \"id\", \"_ver\" FROM \"scope_docs\" WHERE \"id\" ", plan.Keys.Text, StringComparison.Ordinal);
        Assert.EndsWith(" AND \"deleted_at\" IS NOT NULL AND \"tenant_id\" = @p1 AND \"_cur\" = 1", plan.Keys.Text, StringComparison.Ordinal);
        var steps = plan.Then([[id, 2L]]);
        Assert.Contains("SET \"_cur\" = NULL", steps[0].Statement.Text, StringComparison.Ordinal);
        Assert.Contains("\"_cur\" = 1", steps[0].Statement.Text, StringComparison.Ordinal);
        Assert.StartsWith("INSERT INTO \"scope_docs\" (\"id\", \"tenant_id\", \"title\", \"deleted_at\", \"_ver\", \"_cur\", \"_at\") SELECT", steps[1].Statement.Text, StringComparison.Ordinal);
        Assert.Contains("NULL", steps[1].Statement.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC-37 a restore of an entity that keeps no history is still refused by name")]
    [MemberData(nameof(Providers))]
    public void A_restore_without_history_is_refused(string provider)
    {
        var refused = Assert.Throws<RowHistoryModeException>(() => ScopeModel.Query<ScopeSoft>(provider).CompileRestore([], null));

        Assert.Equal(RowHistoryRefusal.Disabled, refused.Reason);
    }

    [Theory(DisplayName = "AC-34 the walk of a hierarchy reads current versions only and still crosses soft-deleted rows")]
    [MemberData(nameof(Providers))]
    public void The_hierarchy_walk_is_scoped_to_current_versions(string provider)
    {
        var text = ScopeModel.Query<ScopeNode>(provider).CompileDescendants(n => n.ParentId, 1L).Text;

        Assert.Equal(3, Count(text, "\"_cur\" = 1"));
        Assert.Equal(1, Count(text, "\"deleted_at\" IS NULL"));
    }

    [Theory(DisplayName = "AC-34 IncludingVersions lifts the version term from the walk and IncludingDeleted the live term from the read")]
    [MemberData(nameof(Providers))]
    public void The_hierarchy_walk_follows_the_flags(string provider)
    {
        var versions = ScopeModel.Query<ScopeNode>(provider).IncludingVersions().CompileDescendants(n => n.ParentId, 1L).Text;
        var deleted = ScopeModel.Query<ScopeNode>(provider).IncludingDeleted().CompileAncestors(n => n.ParentId, 1L).Text;

        Assert.Equal(0, Count(versions, "\"_cur\""));
        Assert.Equal(1, Count(versions, "\"deleted_at\" IS NULL"));
        Assert.Equal(3, Count(deleted, "\"_cur\" = 1"));
        Assert.Equal(0, Count(deleted, "\"deleted_at\" IS NULL"));
    }

    [Theory(DisplayName = "AC-35 an ordinary read of a versioned entity lists its model columns and never the hidden ones")]
    [MemberData(nameof(Providers))]
    public void A_read_lists_the_model_columns(string provider)
    {
        var versioned = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Name == "a").CompileSelect().Text;
        var redacted = ScopeModel.Query<ScopeVersioned>(provider).Redact(r => r.Name).CompileSelect().Text;
        var soft = ScopeModel.Query<ScopeSoft>(provider).CompileSelect().Text;

        Assert.StartsWith("SELECT \"id\", \"name\", \"deleted_at\" FROM \"scope_versioned\"", versioned, StringComparison.Ordinal);
        Assert.StartsWith("SELECT \"id\", NULL AS \"name\", \"deleted_at\" FROM \"scope_versioned\"", redacted, StringComparison.Ordinal);
        Assert.StartsWith("SELECT * FROM \"scope_soft\"", soft, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC-35 the generated get of a versioned entity lists its model columns")]
    public void A_get_by_key_lists_the_model_columns()
    {
        var get = Assert.IsType<Select>(EntityStatements.Get(ScopeModel.Doc, Guid.Empty));

        Assert.Equal(
            ["id", "tenant_id", "title", "deleted_at"],
            get.Columns.Cast<ColumnRef>().Select(c => c.Column).ToArray());
    }

    [Theory(DisplayName = "AC-36 a schema with a foreign key and a versioned entity is refused by name, from the baseline and from the migrations")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_foreign_key_beside_a_versioned_entity_is_refused_by_name(bool migrations)
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var schema = OrmSchema.Of("scope", ScopeModel.Doc, ScopeModel.Child);

        var refused = Assert.Throws<RowHistoryModeException>(() => migrations ? schema.Contributions() : schema.Baseline());

        Assert.Equal("scope_docs", refused.Table);
        Assert.Equal(RowHistoryMode.Orm, refused.Mode);
        Assert.Equal(RowHistoryRefusal.NotAvailable, refused.Reason);
    }

    [Fact(DisplayName = "AC-36 a schema of a versioned entity with no foreign key builds its baseline")]
    public void A_versioned_entity_without_a_foreign_key_builds()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));

        var baseline = OrmSchema.Of("scope", ScopeModel.Doc).Baseline();

        Assert.Equal(["scope_docs", "scope_docs_cur_key"], baseline.Select(n => n is CreateTable t ? t.Table : ((CreateIndex)n).Index));
    }

    [Theory(DisplayName = "AC-39 a typed statement that updates, deletes or upserts a versioned table is refused by name before any command")]
    [MemberData(nameof(TypedWrites))]
    public async Task A_typed_write_of_a_versioned_table_is_refused(Node statement)
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var database = new StatementDatabase();

        var refused = await Assert.ThrowsAsync<RowHistoryModeException>(() => database.Context(SqliteProvider.Instance).ExecuteAsync(statement));

        Assert.Equal("scope_versioned", refused.Table);
        Assert.Equal(RowHistoryRefusal.NotAvailable, refused.Reason);
        Assert.Empty(database.Commands);
    }

    [Theory(DisplayName = "AC-39 a statement compiled by hand that updates, deletes or upserts a versioned table is refused by name, with a message that says what is refused")]
    [MemberData(nameof(TypedWrites))]
    public void A_hand_compiled_write_of_a_versioned_table_is_refused(Node statement)
    {
        var refused = Assert.Throws<RowHistoryModeException>(
            () => StatementCompiler.Compile(statement, SqliteProvider.Instance, StatementKind.Write, "scope_versioned"));

        Assert.Equal(
            "a statement compiled by hand that updates or deletes rows (write through the entity or Query<T>, which write a new version) "
            + "is refused for scope_versioned: it is not available for a table in the row history mode Orm; nothing was executed.",
            refused.Message);
        Assert.Equal(RowHistoryRefusal.NotAvailable, refused.Reason);
    }

    [Fact(DisplayName = "AC-39 the update of an entity's own statements is refused when it is compiled by hand, and its insert and reads are not")]
    public void The_entity_statements_follow_the_same_rule()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        object?[] row = [Guid.NewGuid(), Guid.NewGuid(), "t", null];

        Assert.Throws<RowHistoryModeException>(() => StatementCompiler.Compile(
            EntityStatements.Update(ScopeModel.Doc, row), SqliteProvider.Instance, StatementKind.Write, "scope_docs"));
        Assert.Throws<RowHistoryModeException>(() => StatementCompiler.Compile(
            EntityStatements.Delete(ScopeModel.Doc, Guid.Empty), SqliteProvider.Instance, StatementKind.Write, "scope_docs"));
        StatementCompiler.Compile(EntityStatements.Insert(ScopeModel.Doc, row), SqliteProvider.Instance, StatementKind.Write, "scope_docs");
        StatementCompiler.Compile(EntityStatements.Get(ScopeModel.Doc, Guid.Empty), SqliteProvider.Instance, StatementKind.Read, "scope_docs");
    }

    [Fact(DisplayName = "AC-39 a hand-compiled update of a table that keeps no history, and of an unregistered table, still compiles")]
    public void Other_hand_compiled_writes_still_compile()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var where = new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new IntLit(1))]);

        StatementCompiler.Compile(new Update(new TableRef("scope_soft"), [new Assignment(new ColumnRef("name"), new StringLit("x"))], where),
            SqliteProvider.Instance, StatementKind.Write, "scope_soft");
        StatementCompiler.Compile(new Delete(new TableRef("unregistered_table"), where),
            SqliteProvider.Instance, StatementKind.Write, "unregistered_table");
    }

    [Fact(DisplayName = "AC-39 the refusal of a typed statement and of a foreign key name the operation and do not claim the mode is unavailable in the release")]
    public async Task The_refusals_say_what_is_refused()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var database = new StatementDatabase();
        var where = new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new IntLit(1))]);

        var typed = await Assert.ThrowsAsync<RowHistoryModeException>(
            () => database.Context(SqliteProvider.Instance).ExecuteAsync(new Delete(new TableRef("scope_versioned"), where)));
        var foreignKey = Assert.Throws<RowHistoryModeException>(() => OrmSchema.Of("scope", ScopeModel.Doc, ScopeModel.Child).Baseline());

        Assert.Equal(
            "a typed statement that updates or deletes rows (write through the entity or Query<T>, which write a new version) "
            + "is refused for scope_versioned: it is not available for a table in the row history mode Orm; nothing was executed.",
            typed.Message);
        Assert.DoesNotContain("in this release", foreignKey.Message, StringComparison.Ordinal);
        Assert.Contains("a schema with foreign keys", foreignKey.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC-39 a typed update of a table that keeps no history still runs, and a first insert of a versioned table runs")]
    public async Task Other_typed_writes_still_run()
    {
        _ = ScopeModel.Provider(nameof(SqliteProvider));
        var database = new StatementDatabase();
        var context = database.Context(SqliteProvider.Instance);

        await context.ExecuteAsync(new Update(
            new TableRef("scope_soft"), [new Assignment(new ColumnRef("name"), new StringLit("x"))],
            new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new IntLit(1))])));
        await context.ExecuteAsync(new Insert(
            new TableRef("scope_versioned"), [new ColumnRef("id"), new ColumnRef("name")],
            [new ValuesRow([new IntLit(1), new StringLit("a")])]));

        Assert.Equal(2, database.Commands.Count);
    }

    [Theory(DisplayName = "AC-39 a typed read reads current versions, and the deleted rows a typed read always saw")]
    [MemberData(nameof(Providers))]
    public async Task A_typed_read_sees_current_versions(string provider)
    {
        var database = new StatementDatabase().Answer(new DataTable());
        var context = database.Context(ScopeModel.Provider(provider));

        await context.RowsAsync(new Select([new ColumnRef("name")], new TableRef("scope_versioned")), r => 0);
        database.Answer(new DataTable());
        await context.RowsAsync(new Select([new Star()], new TableRef("scope_soft")), r => 0);

        Assert.Equal("SELECT \"name\" FROM \"scope_versioned\" WHERE \"_cur\" = 1", database.Commands[0].Text);
        Assert.Equal("SELECT * FROM \"scope_soft\"", database.Commands[1].Text);
    }

    [Theory(DisplayName = "AC-36 an UPDATE with RETURNING and a delete with RETURNING of a versioned entity are refused by name before any command")]
    [MemberData(nameof(Providers))]
    public void Returning_of_a_versioned_entity_is_refused(string provider)
    {
        var update = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Id == 1L).Set(r => r.Name, "x");
        var delete = ScopeModel.Query<ScopeVersioned>(provider).Where(r => r.Id == 1L);

        Assert.Contains("cannot return columns", Assert.Throws<NotSupportedException>(() => update.CompileUpdateReturning([r => r.Id])).Message, StringComparison.Ordinal);
        Assert.Contains("cannot return columns", Assert.Throws<NotSupportedException>(() => delete.CompileDeleteReturning([r => r.Id])).Message, StringComparison.Ordinal);
    }

    public static IEnumerable<object[]> Providers() => ScopeModel.Providers();

    public static IEnumerable<object[]> TypedWrites()
    {
        var where = new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new IntLit(1))]);
        var table = new TableRef("scope_versioned");
        yield return [new Update(table, [new Assignment(new ColumnRef("name"), new StringLit("x"))], where)];
        yield return [new Delete(table, where)];
        yield return [new UpdateData("scope_versioned", [new Assignment(new ColumnRef("name"), new StringLit("x"))], where.Terms[0])];
        yield return [new DeleteDataWhere("scope_versioned", where.Terms[0])];
        yield return [new Insert(
            table, [new ColumnRef("id"), new ColumnRef("name")], [new ValuesRow([new IntLit(1), new StringLit("a")])],
            new Conflict([new ColumnRef("id")], null,
                new ConflictUpdate([new Assignment(new ColumnRef("name"), new StringLit("x"))])))];
        yield return [new InsertSelect(
            "scope_versioned", [new ColumnRef("id"), new ColumnRef("name")],
            new Select([new ColumnRef("id"), new ColumnRef("name")], new TableRef("scope_plain")),
            new Conflict([new ColumnRef("id")], null,
                new ConflictUpdate([new Assignment(new ColumnRef("name"), new StringLit("x"))])))];
    }

    private sealed class UndoFailure : DbException;

    private static int Count(string text, string part) =>
        (text.Length - text.Replace(part, "", StringComparison.Ordinal).Length) / Math.Max(part.Length, 1);

    private static string[] Kinds(StatementDatabase database) =>
        database.Commands.Select(c => c.Text switch
        {
            var t when t.StartsWith("SELECT", StringComparison.Ordinal) => "READ",
            var t when t.StartsWith("UPDATE", StringComparison.Ordinal) => "FLIP",
            var t when t.StartsWith("INSERT", StringComparison.Ordinal) => "INSERT",
            var t => t,
        }).ToArray();
}
