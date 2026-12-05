using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-292 on doubles: a statement of kind Write that fails with a driver exception a provider recognises throws the
/// provider-neutral ConstraintViolationException; every other failure passes through as the same object. The driver is
/// a double (DriverFault) and the provider is a double that reads its code, so no database driver is referenced.
/// </summary>
public sealed class ConstraintViolationTests
{
    public ConstraintViolationTests() => UnitRow.Register();

    private static EntityDescriptor Items() => EntityDescriptor.Of("Item", "items", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Code", "code", ColumnType.Text, false, false);

    private static object?[] Row() => [Guid.NewGuid(), "c1"];

    private static OrmContext Context(Exception error, ISqlProvider provider, out FaultingDataSource source)
    {
        source = new FaultingDataSource(error);
        return new OrmContext(source, provider);
    }

    [Theory(DisplayName = "ORML-292 AC1 each kind a provider recognises becomes ConstraintViolationException with the fields it reports")]
    [InlineData("unique", ConstraintViolationKind.Unique)]
    [InlineData("foreign_key", ConstraintViolationKind.ForeignKey)]
    [InlineData("check", ConstraintViolationKind.Check)]
    [InlineData("not_null", ConstraintViolationKind.NotNull)]
    public async Task Each_kind_is_translated(string code, ConstraintViolationKind kind)
    {
        var driver = new DriverFault(code);
        await using var db = Context(driver, new FaultProvider(), out _);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items(), Row()));

        Assert.Equal(kind, error.Kind);
        Assert.Equal("ck_" + code, error.ConstraintName);
        Assert.Equal("items", error.Table);
        Assert.Equal("code", error.Column);
        Assert.Same(driver, error.InnerException);
        Assert.IsAssignableFrom<DbException>(error);
        Assert.Equal(code, error.SqlState);
    }

    [Fact(DisplayName = "ORML-292 AC1 the message names the kind and the identifiers and carries no row value")]
    public async Task The_message_carries_no_row_value()
    {
        await using var db = Context(new DriverFault("unique"), new FaultProvider(), out _);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items(), Row()));

        Assert.Contains("unique", error.Message, StringComparison.Ordinal);
        Assert.Contains("ck_unique", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret@example.org", error.Message, StringComparison.Ordinal);
        Assert.Contains("secret@example.org", error.InnerException!.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-292 AC1 the message names only what the provider reported")]
    [InlineData(ConstraintViolationKind.Unique, null, null, null, "A unique constraint was violated.")]
    [InlineData(ConstraintViolationKind.ForeignKey, "fk_a", null, null, "A foreign key constraint 'fk_a' was violated.")]
    [InlineData(ConstraintViolationKind.Check, null, "t", null, "A check constraint on table 't' was violated.")]
    [InlineData(ConstraintViolationKind.NotNull, null, "t", "c", "A not-null constraint on table 't', column 'c' was violated.")]
    [InlineData(ConstraintViolationKind.Check, null, null, "c", "A check constraint on column 'c' was violated.")]
    [InlineData(ConstraintViolationKind.Unique, "uq", "t", "c", "A unique constraint 'uq' on table 't', column 'c' was violated.")]
    public void The_message_names_only_what_is_reported(ConstraintViolationKind kind, string? name, string? table,
        string? column, string expected)
    {
        var error = new ConstraintViolationException(kind, new DriverFault("x"), name, table, column);

        Assert.Equal(expected, error.Message);
    }

    [Fact(DisplayName = "ORML-292 AC1 a ConstraintViolationException needs the driver exception it wraps")]
    public void The_driver_exception_is_required() =>
        Assert.Throws<ArgumentNullException>(() => new ConstraintViolationException(ConstraintViolationKind.Unique, null!));

    [Fact(DisplayName = "ORML-292 AC1 a failure no provider recognises passes through as the same object")]
    public async Task An_unrecognised_failure_passes_through()
    {
        var driver = new DriverFault("deadlock");
        await using var db = Context(driver, new FaultProvider(), out _);

        var error = await Assert.ThrowsAsync<DriverFault>(() => OrmExec.InsertAsync(db, Items(), Row()));

        Assert.Same(driver, error);
    }

    [Fact(DisplayName = "ORML-292 AC1 a failure that is not a DbException passes through unchanged")]
    public async Task A_non_database_failure_passes_through()
    {
        var failure = new InvalidOperationException("not the database");
        await using var db = Context(failure, new FaultProvider(), out _);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmExec.InsertAsync(db, Items(), Row()));

        Assert.Same(failure, error);
    }

    [Fact(DisplayName = "ORML-292 AC1 a provider that classifies nothing, such as a third-party one, leaves the driver exception")]
    public async Task A_provider_without_the_hook_classifies_nothing()
    {
        var driver = new UnknownFault();
        await using var db = Context(driver, new SilentProvider(), out _);

        var error = await Assert.ThrowsAsync<UnknownFault>(() => OrmExec.InsertAsync(db, Items(), Row()));

        Assert.Same(driver, error);
        Assert.Null(((ISqlProvider)new SilentProvider()).ClassifyConstraintViolation(new DriverFault("unique")));
    }

    [Fact(DisplayName = "ORML-292 AC1 a classifier that itself throws never hides the driver exception")]
    public async Task A_failing_classifier_never_hides_the_driver_error()
    {
        var driver = new UnknownFault();
        await using var db = Context(driver, new BrokenProvider(), out _);

        var error = await Assert.ThrowsAsync<UnknownFault>(() => OrmExec.InsertAsync(db, Items(), Row()));

        Assert.Same(driver, error);
    }

    [Fact(DisplayName = "ORML-292 AC1 only statements that write are classified: a read keeps the driver exception")]
    public async Task A_read_is_not_classified()
    {
        var driver = new DriverFault("unique");
        await using var db = Context(driver, new FaultProvider(), out _);

        var error = await Assert.ThrowsAsync<DriverFault>(() =>
            OrmExec.GetAsync(db, Items(), Guid.NewGuid(), static r => r.GetString(0)));

        Assert.Same(driver, error);
    }

    [Fact(DisplayName = "ORML-292 AC1 update and delete of a row are classified as insert is")]
    public async Task Update_and_delete_are_classified()
    {
        await using var db = Context(new DriverFault("check"), new FaultProvider(), out var source);

        var update = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.UpdateAsync(db, Items(), Row()));
        var delete = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.DeleteAsync(db, Items(), Guid.NewGuid()));

        Assert.Equal(ConstraintViolationKind.Check, update.Kind);
        Assert.Equal(ConstraintViolationKind.Check, delete.Kind);
        Assert.Equal(2, source.Executed.Count);
    }

    [Fact(DisplayName = "ORML-292 AC1 the exception is classified once: an already classified failure is not wrapped again")]
    public async Task A_classified_failure_is_not_wrapped_twice()
    {
        var inner = new ConstraintViolationException(ConstraintViolationKind.Unique, new DriverFault("unique"));
        await using var db = Context(inner, new FaultProvider(), out _);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(db, Items(), Row()));

        Assert.Same(inner, error);
    }

    private sealed class Counter
    {
        public long Id { get; set; }

        public string Name { get; set; } = "";
    }

    [Fact(DisplayName = "ORML-292 AC1 an insert that reads back a database-generated key is classified")]
    public async Task A_generated_key_insert_is_classified()
    {
        var driver = new DriverFault("not_null");
        await using var db = Context(driver, new FaultProvider(), out var source);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertEntityAsync(
            db, Shapes.Counter(), new Counter { Name = "n" }, static e => [e.Id, e.Name], static (e, key) => e.Id = key));

        Assert.Equal(ConstraintViolationKind.NotNull, error.Kind);
        Assert.Same(driver, error.InnerException);
        Assert.Single(source.Executed);
    }

    public static TheoryData<string> ReturningWrites => new()
    {
        "update returning", "delete returning", "upsert returning",
    };

    [Theory(DisplayName = "ORML-292 AC1 a write that returns rows (UPDATE, DELETE, upsert with RETURNING) is classified")]
    [MemberData(nameof(ReturningWrites))]
    public async Task A_write_that_returns_rows_is_classified(string write)
    {
        var driver = new DriverFault("foreign_key");
        await using var db = Context(driver, new FaultProvider(), out var source);
        var rows = new Query<UnitRow>(db, UnitRow.Map).Where(r => r.Name == "a");

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => write switch
        {
            "update returning" => rows.Set(r => r.Name, "b").UpdateReturningAsync([r => r.Id]),
            "delete returning" => rows.DeleteReturningAsync([r => r.Id]),
            _ => new Query<UnitRow>(db, UnitRow.Map).UpsertAsync(
                new Row<UnitRow>().With(r => r.Id, Guid.NewGuid()).With(r => r.Name, "u"),
                [r => r.Id], OnConflict.DoNothing, null, [r => r.Id]),
        });

        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
        Assert.Same(driver, error.InnerException);
        Assert.Single(source.Executed);
    }

    [Fact(DisplayName = "ORML-292 AC1 a write through the gated data source of OrmLite.OpenAsync is classified, with and without RETURNING")]
    public async Task A_write_through_the_gated_data_source_is_classified()
    {
        var driver = new DriverFault("unique");
        var provider = new FaultProvider();
        var source = new FaultingDataSource(driver);
        await using var db = new OrmContext(new GatedDataSource(provider, source, source, source), provider);
        var rows = new Query<UnitRow>(db, UnitRow.Map).Where(r => r.Name == "a");

        var deleted = await Assert.ThrowsAsync<ConstraintViolationException>(() => rows.DeleteAsync());
        var updated = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            rows.Set(r => r.Name, "b").UpdateReturningAsync([r => r.Id]));
        var read = await Assert.ThrowsAsync<DriverFault>(() => rows.ToListAsync());

        Assert.Equal(ConstraintViolationKind.Unique, deleted.Kind);
        Assert.Equal(ConstraintViolationKind.Unique, updated.Kind);
        Assert.Same(driver, deleted.InnerException);
        Assert.Same(driver, read);
        Assert.Equal(3, source.Executed.Count);
    }

    [Fact(DisplayName = "ORML-292 AC1 every write on the connection of a unit of work is classified, a query write and a named lock alike")]
    public async Task A_write_in_a_unit_of_work_is_classified()
    {
        var driver = new DriverFault("check");
        await using var db = Context(driver, new FaultProvider(), out var source);
        await using var unit = await UnitOfWork.BeginAsync(db);

        var deleted = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            new Query<UnitRow>(db, UnitRow.Map).Where(r => r.Name == "a").On(unit).DeleteAsync());
        var locked = await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.LockAsync("k"));

        Assert.Equal(ConstraintViolationKind.Check, deleted.Kind);
        Assert.Equal(ConstraintViolationKind.Check, locked.Kind);
        Assert.Same(driver, locked.InnerException);
        Assert.Equal(2, source.Executed.Count);
    }

    [Fact(DisplayName = "ORML-292 AC1 a statement is read by the provider that compiled it, not by the provider of the unit of work it runs on")]
    public async Task A_statement_wins_over_the_provider_of_its_unit_of_work()
    {
        var driver = new DriverFault("check");
        var source = new FaultingDataSource(driver);
        await using var unitDb = new OrmContext(source, new OtherProvider());
        await using var unit = await UnitOfWork.BeginAsync(unitDb);
        await using var statementDb = new OrmContext(source, new FaultProvider());
        await using var silentDb = new OrmContext(source, new SilentProvider());

        var read = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            OrmExec.InsertAsync(statementDb, unit.Connection, Items(), Row()));
        var other = await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.LockAsync("k"));
        var kept = await Assert.ThrowsAsync<DriverFault>(() =>
            OrmExec.InsertAsync(silentDb, unit.Connection, Items(), Row()));

        Assert.Equal("ck_check", read.ConstraintName);
        Assert.Equal("other_check", other.ConstraintName);
        Assert.Same(driver, kept);
    }

    [Fact(DisplayName = "ORML-292 AC1 a unit of work reads a failure through the provider of its own context only")]
    public async Task A_unit_of_work_classifies_through_its_own_provider_only()
    {
        var driver = new DriverFault("check");
        await using var db = Context(driver, new SilentProvider(), out _);
        await using var unit = await UnitOfWork.BeginAsync(db);

        var kept = await Assert.ThrowsAsync<DriverFault>(() => unit.LockAsync("k"));

        Assert.Same(driver, kept);
    }

    [Fact(DisplayName = "ORML-292 AC1 a context reads a failure through its own provider only, whichever contexts were made before or after")]
    public async Task A_context_classifies_through_its_own_provider_only()
    {
        await using var before = Context(new DriverFault("unique"), new FaultProvider(), out _);
        var driver = new DriverFault("unique");
        await using var silent = Context(driver, new SilentProvider(), out _);
        await using var after = Context(new DriverFault("unique"), new FaultProvider(), out _);

        var kept = await Assert.ThrowsAsync<DriverFault>(() => OrmExec.InsertAsync(silent, Items(), Row()));
        await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(before, Items(), Row()));
        await Assert.ThrowsAsync<ConstraintViolationException>(() => OrmExec.InsertAsync(after, Items(), Row()));
        var again = await Assert.ThrowsAsync<DriverFault>(() => OrmExec.InsertAsync(silent, Items(), Row()));

        Assert.Same(driver, kept);
        Assert.Same(driver, again);
    }

    private sealed class GraphRoot
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = "";
    }

    [Fact(DisplayName = "ORML-292 AC1 a graph save keeps its GraphSaveException and carries the violation as its inner exception")]
    public async Task A_graph_save_carries_the_violation()
    {
        var descriptor = EntityDescriptor.Of(typeof(GraphRoot).FullName!, "graph_roots", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false);
        OrmMeta.Register<GraphRoot>(descriptor);
        GraphSaveModel.Register(new GraphSaveEntityBinding<GraphRoot, Guid>(descriptor,
            static root => [root.Id, root.Name], static root => root.Id, static _ => new GraphRoot(), []));
        var driver = new DriverFault("foreign_key");
        await using var db = Context(driver, new FaultProvider(), out var source);
        var plan = new GraphSavePlan(GraphSaveIntents.Empty, GraphSavePermissions.None,
            new GraphSaveLimits(new GraphSaveTraversalLimits(1, 1, 1), new GraphSaveWorkLimits(1, 1, 1)));

        var error = await Assert.ThrowsAsync<GraphSaveException>(() => GraphSave.SaveAsync(db,
            new GraphSaveRequest<GraphRoot>(new GraphRoot { Id = Guid.NewGuid(), Name = "r" }, GraphSaveIntent.Insert, plan)));

        Assert.Equal(GraphSaveError.ProviderFailure, error.Error);
        Assert.Equal(GraphSaveOutcome.RolledBack, error.Outcome);
        var violation = Assert.IsType<ConstraintViolationException>(error.InnerException);
        Assert.Equal(ConstraintViolationKind.ForeignKey, violation.Kind);
        Assert.Same(driver, violation.InnerException);
        Assert.Single(source.Executed);
    }

    [Theory(DisplayName =
        "ORML-292 AC2 PostgreSQL maps the five states 23505, 23503, 23001, 23514, 23502 and nothing else")]
    [InlineData("23505", ConstraintViolationKind.Unique)]
    [InlineData("23503", ConstraintViolationKind.ForeignKey)]
    [InlineData("23001", ConstraintViolationKind.ForeignKey)]
    [InlineData("23514", ConstraintViolationKind.Check)]
    [InlineData("23502", ConstraintViolationKind.NotNull)]
    public void PostgreSQL_maps_the_five_states(string state, ConstraintViolationKind kind) =>
        Assert.Equal(kind, PostgresProvider.ConstraintKindOf(state));

    [Theory(DisplayName = "ORML-292 AC2 PostgreSQL leaves every other state to the driver: exclusion, the class itself, deadlock, no state")]
    [InlineData("23P01")]
    [InlineData("23000")]
    [InlineData("40P01")]
    [InlineData("")]
    [InlineData(null)]
    public void PostgreSQL_maps_no_other_state(string? state) =>
        Assert.Null(PostgresProvider.ConstraintKindOf(state));

    [Theory(DisplayName = "ORML-292 AC2 SQLite maps the extended result codes of unique, primary key, rowid, foreign key, check and not-null")]
    [InlineData(2067, ConstraintViolationKind.Unique)]
    [InlineData(1555, ConstraintViolationKind.Unique)]
    [InlineData(2579, ConstraintViolationKind.Unique)]
    [InlineData(787, ConstraintViolationKind.ForeignKey)]
    [InlineData(275, ConstraintViolationKind.Check)]
    [InlineData(1299, ConstraintViolationKind.NotNull)]
    public void SQLite_maps_the_extended_codes(int code, ConstraintViolationKind kind) =>
        Assert.Equal(kind, SqliteProvider.ConstraintKindOf(code));

    [Theory(DisplayName = "ORML-292 AC2 SQLite leaves every other code to the driver: the plain constraint code, trigger, datatype, function, vtab, busy, none")]
    [InlineData(19)]
    [InlineData(1811)]
    [InlineData(3091)]
    [InlineData(3347)]
    [InlineData(1043)]
    [InlineData(2323)]
    [InlineData(5)]
    [InlineData(0)]
    public void SQLite_maps_no_other_code(int code) =>
        Assert.Null(SqliteProvider.ConstraintKindOf(code));

    [Fact(DisplayName = "ORML-292 AC2 the real providers recognise only their own driver's exception")]
    public void The_real_providers_ignore_a_foreign_driver_exception()
    {
        var foreign = new DriverFault("23505");

        Assert.Null(PostgresProvider.Instance.ClassifyConstraintViolation(foreign));
        Assert.Null(SqliteProvider.Instance.ClassifyConstraintViolation(foreign));
    }

    /// <summary>A provider double: renders as PostgreSQL and reads DriverFault codes like a real provider reads its driver's.</summary>
    private sealed class FaultProvider : ISqlProvider
    {
        public string Id => "fault";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public ConstraintViolationException? ClassifyConstraintViolation(DbException error) => error is DriverFault fault
            && fault.Code is "unique" or "foreign_key" or "check" or "not_null"
            ? new ConstraintViolationException(fault.Code switch
            {
                "unique" => ConstraintViolationKind.Unique,
                "foreign_key" => ConstraintViolationKind.ForeignKey,
                "check" => ConstraintViolationKind.Check,
                _ => ConstraintViolationKind.NotNull,
            }, fault, "ck_" + fault.Code, "items", "code")
            : null;
    }

    /// <summary>A second classifying provider double, whose answers differ from FaultProvider's by the constraint name.</summary>
    private sealed class OtherProvider : ISqlProvider
    {
        public string Id => "other";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public ConstraintViolationException? ClassifyConstraintViolation(DbException error) => error is DriverFault fault
            ? new ConstraintViolationException(ConstraintViolationKind.Check, fault, "other_" + fault.Code)
            : null;
    }

    /// <summary>A third-party provider that has not adopted the hook.</summary>
    private sealed class SilentProvider : ISqlProvider
    {
        public string Id => "silent";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);
    }

    private sealed class BrokenProvider : ISqlProvider
    {
        public string Id => "broken";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public ConstraintViolationException? ClassifyConstraintViolation(DbException error) =>
            throw new InvalidOperationException("the classifier is broken");
    }
}
