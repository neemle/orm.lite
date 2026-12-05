using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Integration.Model;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-292 AC3 on a real engine: each constraint kind is provoked through the write paths of the ORM (a row insert, a
/// row update and delete, a bulk insert, a unit of work and a graph save) and the exception says the kind and, where the
/// driver reports them, the constraint, the table and the column. The tables are made by hand so that one of them
/// carries a named unique, check and foreign key constraint and a not-null column on both engines.
/// </summary>
public abstract class ConstraintViolationTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    private const string ParentsDdl = "CREATE TABLE IF NOT EXISTS cv_parents (id bigint PRIMARY KEY)";

    private const string ItemsDdl = "CREATE TABLE IF NOT EXISTS cv_items (id bigint PRIMARY KEY, code text NOT NULL, "
        + "qty integer NOT NULL, parent_id bigint, CONSTRAINT uq_cv_items_code UNIQUE (code), "
        + "CONSTRAINT ck_cv_items_qty CHECK (qty >= 0), "
        + "CONSTRAINT fk_cv_items_parent FOREIGN KEY (parent_id) REFERENCES cv_parents (id))";

    private static readonly EntityDescriptor Parents = EntityDescriptor.Of("CvParent", "cv_parents", false)
        .Property("Id", "id", ColumnType.Int64, false, true);

    private static readonly EntityDescriptor Items = EntityDescriptor.Of("CvItem", "cv_items", false)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Code", "code", ColumnType.Text, false, false)
        .Property("Qty", "qty", ColumnType.Int32, false, false)
        .Property("ParentId", "parent_id", ColumnType.Int64, true, false);

    // ORML-363: a parent key that a child references with ON DELETE RESTRICT and ON UPDATE RESTRICT. The referenced
    // column is a unique column of its own, so a parent key update can be made through the keyed update of the ORM.
    private const string RestrictParentsDdl = "CREATE TABLE IF NOT EXISTS cv_rparents (id bigint PRIMARY KEY, "
        + "ref_code text NOT NULL UNIQUE)";

    private const string RestrictChildrenDdl = "CREATE TABLE IF NOT EXISTS cv_rchildren (id bigint PRIMARY KEY, "
        + "parent_ref text, CONSTRAINT fk_cv_rchildren_parent FOREIGN KEY (parent_ref) "
        + "REFERENCES cv_rparents (ref_code) ON DELETE RESTRICT ON UPDATE RESTRICT)";

    private static readonly EntityDescriptor RestrictParents =
        EntityDescriptor.Of("CvRestrictParent", "cv_rparents", false)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("RefCode", "ref_code", ColumnType.Text, false, false);

    private static readonly EntityDescriptor RestrictChildren =
        EntityDescriptor.Of("CvRestrictChild", "cv_rchildren", false)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("ParentRef", "parent_ref", ColumnType.Text, true, false);

    private static long s_next = DateTime.UtcNow.Ticks;

    /// <summary>What this engine's driver reports about the violated constraint.</summary>
    protected abstract bool ReportsNames { get; }

    /// <summary>The driver exception inside the ORM's exception: its type and its documented code.</summary>
    protected abstract void AssertDriver(ConstraintViolationException error, ConstraintViolationKind kind);

    private static long Id() => Interlocked.Increment(ref s_next);

    private async Task<OrmContext> ArrangedAsync()
    {
        var db = Db;
        await using var conn = Engine.Raw();
        await conn.OpenAsync();
        foreach (var ddl in new[] { ParentsDdl, ItemsDdl })
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = ddl;
            await cmd.ExecuteNonQueryAsync();
        }
        return db;
    }

    /// <summary>A key no earlier row of this class has used.</summary>
    protected static long NewId() => Id();

    /// <summary>Runs one statement of hand-written DDL on the engine, outside the ORM.</summary>
    protected async Task ExecuteRawAsync(string sql)
    {
        await using var conn = Engine.Raw();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>One parent and one child that references it with RESTRICT: the context, parent id and key.</summary>
    protected async Task<(OrmContext Db, long Parent, string Key)> ArrangedRestrictAsync()
    {
        await ExecuteRawAsync(RestrictParentsDdl);
        await ExecuteRawAsync(RestrictChildrenDdl);
        var key = Code();
        var parent = Id();
        await OrmExec.InsertAsync(Db, RestrictParents, [parent, key]);
        await OrmExec.InsertAsync(Db, RestrictChildren, [Id(), key]);
        return (Db, parent, key);
    }

    /// <summary>Deletes the parent that a RESTRICT key still references; the statement fails.</summary>
    protected static Task DeleteRestrictParentAsync(OrmContext db, long parent) =>
        OrmExec.DeleteAsync(db, RestrictParents, parent);

    /// <summary>Changes the referenced key of the parent a RESTRICT key still references; it fails.</summary>
    protected static Task UpdateRestrictParentAsync(OrmContext db, long parent) =>
        OrmExec.UpdateAsync(db, RestrictParents, [parent, Code()]);

    /// <summary>The parent row and the child row are both still there, with the key the parent was made with.</summary>
    protected async Task AssertRestrictUnchangedAsync(long parent, string key)
    {
        Assert.Equal(1, await Engine.ScalarAsync(
            "SELECT COUNT(*) FROM cv_rparents WHERE id = " + parent + " AND ref_code = '" + key + "'"));
        Assert.Equal(1, await Engine.ScalarAsync("SELECT COUNT(*) FROM cv_rchildren WHERE parent_ref = '" + key + "'"));
    }

    private static string Code() => "code-" + Guid.NewGuid().ToString("N");

    private void Expect(ConstraintViolationException error, ConstraintViolationKind kind, string? constraint,
        string? table = "cv_items", string? column = null)
    {
        Assert.Equal(kind, error.Kind);
        Assert.Equal(ReportsNames ? constraint : null, error.ConstraintName);
        Assert.Equal(ReportsNames ? table : null, error.Table);
        Assert.Equal(ReportsNames ? column : null, error.Column);
        Assert.IsAssignableFrom<DbException>(error);
        AssertDriver(error, kind);
    }

    [SkippableFact(DisplayName = "ORML-292 AC3 a duplicate unique value on an insert is Unique with the constraint and table")]
    public async Task A_duplicate_unique_value_is_Unique()
    {
        var db = await ArrangedAsync();
        var code = Code();
        await OrmExec.InsertAsync(db, Items, [Id(), code, 1, null]);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items, [Id(), code, 1, null]));

        Expect(error, ConstraintViolationKind.Unique, "uq_cv_items_code");
        Assert.DoesNotContain(code, error.Message, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "ORML-292 AC3 a duplicate primary key is Unique")]
    public async Task A_duplicate_primary_key_is_Unique()
    {
        var db = await ArrangedAsync();
        var id = Id();
        await OrmExec.InsertAsync(db, Items, [id, Code(), 1, null]);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items, [id, Code(), 1, null]));

        Expect(error, ConstraintViolationKind.Unique, "cv_items_pkey");
    }

    [SkippableFact(DisplayName = "ORML-292 AC3 a missing parent on an insert is ForeignKey")]
    public async Task A_missing_parent_is_ForeignKey()
    {
        var db = await ArrangedAsync();

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items, [Id(), Code(), 1, Id()]));

        Expect(error, ConstraintViolationKind.ForeignKey, "fk_cv_items_parent");
    }

    [SkippableFact(DisplayName = "ORML-292 AC3 deleting a parent that a row still references is ForeignKey")]
    public async Task Deleting_a_referenced_parent_is_ForeignKey()
    {
        var db = await ArrangedAsync();
        var parent = Id();
        await OrmExec.InsertAsync(db, Parents, [parent]);
        await OrmExec.InsertAsync(db, Items, [Id(), Code(), 1, parent]);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.DeleteAsync(db, Parents, parent));

        Expect(error, ConstraintViolationKind.ForeignKey, "fk_cv_items_parent");
    }

    [SkippableFact(DisplayName = "ORML-292 AC3 an update past a check constraint is Check and changes nothing")]
    public async Task An_update_past_a_check_is_Check()
    {
        var db = await ArrangedAsync();
        var id = Id();
        await OrmExec.InsertAsync(db, Items, [id, Code(), 5, null]);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.UpdateAsync(db, Items, [id, Code(), -1, null]));

        Expect(error, ConstraintViolationKind.Check, "ck_cv_items_qty");
        Assert.Equal(5, await Engine.ScalarAsync("SELECT qty FROM cv_items WHERE id = " + id));
    }

    [SkippableFact(DisplayName = "ORML-292 AC3 an insert of a check-failing row is Check")]
    public async Task An_insert_past_a_check_is_Check()
    {
        var db = await ArrangedAsync();

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items, [Id(), Code(), -3, null]));

        Expect(error, ConstraintViolationKind.Check, "ck_cv_items_qty");
    }

    [SkippableFact(DisplayName = "ORML-292 AC3 a null in a not-null column is NotNull, with the column where the driver reports it")]
    public async Task A_null_in_a_required_column_is_NotNull()
    {
        var db = await ArrangedAsync();

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items, [Id(), null, 1, null]));

        Assert.Equal(ConstraintViolationKind.NotNull, error.Kind);
        Assert.Null(error.ConstraintName);
        Assert.Equal(ReportsNames ? "cv_items" : null, error.Table);
        Assert.Equal(ReportsNames ? "code" : null, error.Column);
        AssertDriver(error, ConstraintViolationKind.NotNull);
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 a unit of work reports the violation and the failed unit leaves nothing behind")]
    public async Task A_unit_of_work_reports_the_violation()
    {
        var db = await ArrangedAsync();
        var code = Code();
        var first = Id();

        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            await OrmExec.InsertAsync(db, unit.Connection, Items, [first, code, 1, null]);
            var error = await Assert.ThrowsAsync<ConstraintViolationException>(
                () => OrmExec.InsertAsync(db, unit.Connection, Items, [Id(), code, 1, null]));
            Expect(error, ConstraintViolationKind.Unique, "uq_cv_items_code");
        }

        Assert.Equal(0, await Engine.ScalarAsync("SELECT COUNT(*) FROM cv_items WHERE id = " + first));
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 a bulk insert with a duplicate key is Unique and writes none of its rows")]
    public async Task A_bulk_insert_with_a_duplicate_key_is_Unique()
    {
        var db = Db;
        var order = Guid.NewGuid();

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => LineOrm.Query(db).InsertManyAsync([
            new Row<Line>().With(l => l.OrderId, order).With(l => l.Code, "a").With(l => l.Qty, 1),
            new Row<Line>().With(l => l.OrderId, order).With(l => l.Code, "a").With(l => l.Qty, 2),
        ]));

        Assert.Equal(ConstraintViolationKind.Unique, error.Kind);
        Assert.Equal(ReportsNames ? "it_lines" : null, error.Table);
        AssertDriver(error, ConstraintViolationKind.Unique);
        Assert.Equal(0, await Engine.ScalarAsync("SELECT COUNT(*) FROM it_lines WHERE code = 'a'"));
    }

    // A type parameter reaches the runtime: a direct SaveAsync<Child> call is refused at build time by the analyzer.
    private static Task<GraphSaveResult> Save<T>(OrmContext db, GraphSaveRequest<T> request) where T : class =>
        GraphSave.SaveAsync(db, request);

    [SkippableFact(DisplayName = "ORML-292 AC1 a graph save keeps its GraphSaveException and carries the violation as its inner exception")]
    public async Task A_graph_save_carries_the_violation()
    {
        var db = await ArrangedAsync();
        var child = new Child { Id = Guid.NewGuid(), ParentId = Guid.NewGuid() };
        var plan = new GraphSavePlan(GraphSaveIntents.Empty, GraphSavePermissions.None,
            new GraphSaveLimits(new GraphSaveTraversalLimits(1, 1, 1), new GraphSaveWorkLimits(1, 1, 1)));

        var error = await Assert.ThrowsAsync<GraphSaveException>(() => Save(db, new GraphSaveRequest<Child>(child, GraphSaveIntent.Insert, plan)));

        Assert.Equal(GraphSaveError.ProviderFailure, error.Error);
        Assert.Equal(GraphSaveOutcome.RolledBack, error.Outcome);
        var violation = Assert.IsType<ConstraintViolationException>(error.InnerException);
        Assert.Equal(ConstraintViolationKind.ForeignKey, violation.Kind);
        Assert.Equal(ReportsNames ? "fk_it_child_parent" : null, violation.ConstraintName);
        AssertDriver(violation, ConstraintViolationKind.ForeignKey);
        Assert.Equal(0, await Engine.ScalarAsync("SELECT COUNT(*) FROM it_children"));
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 a statement the driver fails for another reason keeps the driver exception")]
    public async Task Another_failure_is_not_translated()
    {
        var db = await ArrangedAsync();
        var missing = EntityDescriptor.Of("CvGone", "cv_no_such_table", false)
            .Property("Id", "id", ColumnType.Int64, false, true);

        var error = await Assert.ThrowsAnyAsync<DbException>(() => OrmExec.InsertAsync(db, missing, [Id()]));

        Assert.IsNotType<ConstraintViolationException>(error);
        Assert.IsType(DriverType, error);
    }

    protected abstract Type DriverType { get; }
}

public sealed class SqliteConstraintViolationTests(SqliteEngine engine) : ConstraintViolationTests<SqliteEngine>(engine)
{
    protected override bool ReportsNames => false;

    protected override Type DriverType => typeof(SqliteException);

    protected override void AssertDriver(ConstraintViolationException error, ConstraintViolationKind kind)
    {
        var driver = Assert.IsType<SqliteException>(error.InnerException);
        Assert.Equal(19, driver.SqliteErrorCode);
        Assert.Contains(driver.SqliteExtendedErrorCode, kind switch
        {
            ConstraintViolationKind.Unique => new[] { 2067, 1555 },
            ConstraintViolationKind.ForeignKey => [787],
            ConstraintViolationKind.Check => [275],
            _ => [1299],
        });
    }

    // Measured through the shipped Microsoft.Data.Sqlite: a RESTRICT parent delete or update reports the extended code
    // 1811 (SQLITE_CONSTRAINT_TRIGGER), which a trigger RAISE reports too, so the library leaves it unclassified.
    [SkippableFact(DisplayName =
        "ORML-363 AC2 AC3 a parent delete blocked by ON DELETE RESTRICT stays the SqliteException, extended code 1811")]
    public async Task A_restrict_blocked_parent_delete_stays_the_driver_exception()
    {
        var (db, parent, key) = await ArrangedRestrictAsync();

        var error = await Assert.ThrowsAsync<SqliteException>(() => DeleteRestrictParentAsync(db, parent));

        Assert.Equal(19, error.SqliteErrorCode);
        Assert.Equal(1811, error.SqliteExtendedErrorCode);
        Assert.Null(SqliteProvider.Instance.ClassifyConstraintViolation(error));
        await AssertRestrictUnchangedAsync(parent, key);
    }

    [SkippableFact(DisplayName =
        "ORML-363 AC2 AC3 a parent key update blocked by ON UPDATE RESTRICT stays the SqliteException, code 1811")]
    public async Task A_restrict_blocked_parent_update_stays_the_driver_exception()
    {
        var (db, parent, key) = await ArrangedRestrictAsync();

        var error = await Assert.ThrowsAsync<SqliteException>(() => UpdateRestrictParentAsync(db, parent));

        Assert.Equal(1811, error.SqliteExtendedErrorCode);
        Assert.Null(SqliteProvider.Instance.ClassifyConstraintViolation(error));
        await AssertRestrictUnchangedAsync(parent, key);
    }

    [SkippableFact(DisplayName =
        "ORML-363 AC2 a trigger RAISE reports the same extended code 1811 and is not turned into a ForeignKey")]
    public async Task A_trigger_raise_reports_1811_and_is_not_classified()
    {
        await ExecuteRawAsync("CREATE TABLE IF NOT EXISTS cv_trg (id bigint PRIMARY KEY)");
        await ExecuteRawAsync("CREATE TRIGGER IF NOT EXISTS cv_trg_refuse BEFORE INSERT ON cv_trg "
            + "BEGIN SELECT RAISE(ABORT, 'FOREIGN KEY constraint failed'); END");
        var target = EntityDescriptor.Of("CvTrigger", "cv_trg", false)
            .Property("Id", "id", ColumnType.Int64, false, true);

        var error = await Assert.ThrowsAsync<SqliteException>(() => OrmExec.InsertAsync(Db, target, [NewId()]));

        Assert.Equal(1811, error.SqliteExtendedErrorCode);
        Assert.Null(SqliteProvider.Instance.ClassifyConstraintViolation(error));
    }
}

public sealed class PostgresConstraintViolationTests(PostgresEngine engine) : ConstraintViolationTests<PostgresEngine>(engine)
{
    protected override bool ReportsNames => true;

    protected override Type DriverType => typeof(PostgresException);

    protected override void AssertDriver(ConstraintViolationException error, ConstraintViolationKind kind)
    {
        var driver = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(kind switch
        {
            ConstraintViolationKind.Unique => "23505",
            ConstraintViolationKind.ForeignKey => "23503",
            ConstraintViolationKind.Check => "23514",
            _ => "23502",
        }, driver.SqlState);
        Assert.Equal(driver.SqlState, error.SqlState);
    }

    [SkippableFact(DisplayName =
        "ORML-363 AC1 AC3 a parent delete blocked by ON DELETE RESTRICT is ForeignKey (23001), changes nothing")]
    public async Task A_restrict_blocked_parent_delete_is_ForeignKey()
    {
        var (db, parent, key) = await ArrangedRestrictAsync();

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => DeleteRestrictParentAsync(db, parent));

        AssertRestrictViolation(error);
        await AssertRestrictUnchangedAsync(parent, key);
    }

    [SkippableFact(DisplayName =
        "ORML-363 AC1 AC3 a parent key update blocked by ON UPDATE RESTRICT is ForeignKey (23001), changes nothing")]
    public async Task A_restrict_blocked_parent_update_is_ForeignKey()
    {
        var (db, parent, key) = await ArrangedRestrictAsync();

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => UpdateRestrictParentAsync(db, parent));

        AssertRestrictViolation(error);
        await AssertRestrictUnchangedAsync(parent, key);
    }

    // The driver reports the constraint and the REFERENCING table for a RESTRICT block, as it does for 23503.
    private static void AssertRestrictViolation(ConstraintViolationException error)
    {
        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
        Assert.Equal("fk_cv_rchildren_parent", error.ConstraintName);
        Assert.Equal("cv_rchildren", error.Table);
        var driver = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal("23001", driver.SqlState);
        Assert.Equal("23001", error.SqlState);
    }

    // ORML-363 F15 FULL round 1: the kind is read from the SQLSTATE alone, so a user RAISE with ERRCODE
    // restrict_violation is a ForeignKey with no constraint name, table or column (docs/providers.md says so).
    [SkippableFact(DisplayName =
        "ORML-363 AC1 a user RAISE with ERRCODE restrict_violation is ForeignKey with no constraint name or table")]
    public async Task A_user_raise_with_the_restrict_state_is_ForeignKey_without_names()
    {
        await ExecuteRawAsync("CREATE TABLE IF NOT EXISTS cv_rraise (id bigint PRIMARY KEY)");
        await ExecuteRawAsync("CREATE OR REPLACE FUNCTION cv_rraise_refuse() RETURNS trigger LANGUAGE plpgsql AS $f$ "
            + "BEGIN RAISE EXCEPTION 'refused' USING ERRCODE = 'restrict_violation'; END $f$");
        await ExecuteRawAsync("DROP TRIGGER IF EXISTS cv_rraise_t ON cv_rraise");
        await ExecuteRawAsync("CREATE TRIGGER cv_rraise_t BEFORE INSERT ON cv_rraise FOR EACH ROW "
            + "EXECUTE FUNCTION cv_rraise_refuse()");
        var target = EntityDescriptor.Of("CvRaise", "cv_rraise", false)
            .Property("Id", "id", ColumnType.Int64, false, true);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(
            () => OrmExec.InsertAsync(Db, target, [NewId()]));

        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
        Assert.Null(error.ConstraintName);
        Assert.Null(error.Table);
        Assert.Null(error.Column);
        Assert.Equal("23001", Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }
}
