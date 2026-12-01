using System.Data.Common;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-292 AC1 on a real engine, one test for each way the library runs a write: the statement that reads back a
/// generated key (a scalar), the one that returns rows (UPDATE, DELETE and upsert with RETURNING), the one that returns
/// nothing, and the one inside a unit of work. Each fails on a constraint and must say so as one ConstraintViolationException.
/// </summary>
public abstract class ConstraintViolationWritePathTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    [SkippableFact(DisplayName = "ORML-292 AC1 a generated-key insert with a null in a required column is NotNull")]
    public async Task A_generated_key_insert_is_classified()
    {
        var db = Db;
        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => TicketOrm.InsertAsync(db, new Ticket { Title = null! }));
        Assert.Equal(ConstraintViolationKind.NotNull, error.Kind);
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 UpdateReturningAsync into a missing parent is ForeignKey")]
    public async Task An_update_returning_is_classified()
    {
        var db = Db;
        var parent = Guid.NewGuid();
        var child = Guid.NewGuid();
        await ParentOrm.InsertAsync(db, new Parent { Id = parent });
        await ChildOrm.InsertAsync(db, new Child { Id = child, ParentId = parent });
        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ChildOrm.Query(db).Set(c => c.ParentId, Guid.NewGuid()).Where(c => c.Id == child).UpdateReturningAsync([c => c.Id]));
        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 Query().Set().UpdateAsync into a missing parent is ForeignKey")]
    public async Task A_query_update_is_classified()
    {
        var db = Db;
        var parent = Guid.NewGuid();
        var child = Guid.NewGuid();
        await ParentOrm.InsertAsync(db, new Parent { Id = parent });
        await ChildOrm.InsertAsync(db, new Child { Id = child, ParentId = parent });
        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ChildOrm.Query(db).Set(c => c.ParentId, Guid.NewGuid()).Where(c => c.Id == child).UpdateAsync());
        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 UpsertAsync with returning of a child without its parent is ForeignKey")]
    public async Task An_upsert_returning_is_classified()
    {
        var db = Db;
        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => ChildOrm.Query(db).UpsertAsync(
            new Row<Child>().With(c => c.Id, Guid.NewGuid()).With(c => c.ParentId, Guid.NewGuid()),
            [c => c.Id], OnConflict.DoNothing, null, [c => c.Id]));
        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 UpsertAsync without returning of a child without its parent is ForeignKey")]
    public async Task An_upsert_is_classified()
    {
        var db = Db;
        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => ChildOrm.Query(db).UpsertAsync(
            new Row<Child>().With(c => c.Id, Guid.NewGuid()).With(c => c.ParentId, Guid.NewGuid()),
            [c => c.Id], OnConflict.DoNothing));
        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 a row insert inside a unit of work with a missing parent is ForeignKey")]
    public async Task A_row_insert_in_a_unit_of_work_is_classified()
    {
        var db = Db;
        var child = Guid.NewGuid();
        await using var unit = await UnitOfWork.BeginAsync(db);
        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            ChildOrm.InsertAsync(db, unit.Connection, new Child { Id = child, ParentId = Guid.NewGuid() }));
        Assert.Equal(ConstraintViolationKind.ForeignKey, error.Kind);
    }

    [SkippableFact(DisplayName = "ORML-292 AC1 a provider that wraps another and does not pass the classification on keeps the driver's exception")]
    public async Task A_wrapper_that_does_not_pass_the_call_on_keeps_the_driver_exception()
    {
        var wrapped = new OrmContext(Db.DataSource, new UnforwardingProvider(Db.Provider));
        var id = Guid.NewGuid();
        await ParentOrm.InsertAsync(wrapped, new Parent { Id = id });

        var error = await Assert.ThrowsAnyAsync<DbException>(() => ParentOrm.InsertAsync(wrapped, new Parent { Id = id }));

        Assert.IsNotType<ConstraintViolationException>(error);
        var translated = await Assert.ThrowsAsync<ConstraintViolationException>(() => ParentOrm.InsertAsync(Db, new Parent { Id = id }));
        Assert.Equal(ConstraintViolationKind.Unique, translated.Kind);
        Assert.Equal(error.GetType(), translated.InnerException!.GetType());
    }

    [SkippableFact(DisplayName = "ORML-292 a statement the real provider compiled equals the one rebuilt from its public parts, and only that")]
    public void A_compiled_statement_equals_its_rebuild_from_the_public_parts()
    {
        var compiled = StatementCompiler.Compile(new Select([new Param(0, 1)]), Db.Provider, StatementKind.Write);

        var rebuilt = new Statement(compiled.Text, compiled.Parameters, compiled.Kind);

        Assert.Equal(compiled, rebuilt);
        Assert.Equal(compiled.GetHashCode(), rebuilt.GetHashCode());
        Assert.False(compiled.Equals(null));
        Assert.NotEqual(compiled, rebuilt with { Kind = StatementKind.Read });
    }

    // A provider that answers as the one it wraps does but leaves the constraint-violation member at its default.
    private sealed class UnforwardingProvider(ISqlProvider inner) : ISqlProvider
    {
        public string Id => inner.Id;

        public CapabilitySet Capabilities => inner.Capabilities;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default) =>
            inner.EnterWriteAsync(source, ct);
    }
}

public sealed class SqliteConstraintViolationWritePathTests(SqliteEngine engine) : ConstraintViolationWritePathTests<SqliteEngine>(engine);

public sealed class PostgresConstraintViolationWritePathTests(PostgresEngine engine) : ConstraintViolationWritePathTests<PostgresEngine>(engine);
