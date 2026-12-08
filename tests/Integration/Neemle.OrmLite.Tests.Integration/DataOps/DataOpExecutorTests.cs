using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.DataOps;

// ORML-284 AC9 (I7) on a real engine: the two nodes the builder records run through OrmContext.ExecuteAsync and in a
// UnitOfWork, which compile them as writes: a unit's commit persists, its dispose restores, the row count is the executor's,
// and a violated unique constraint is the provider-neutral ConstraintViolationException (a migration raises the driver's).
public sealed class DataOpExecutorTests
{
    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("dop_e", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("u", ColumnType.Int32)
                .Column("v", ColumnType.Int32))
            .CreateUniqueIndex("uq_dop_e_u", "dop_e", "u")
            .InsertData("dop_e", ["id", "u", "v"], [1L, 1, 10], [2L, 2, 20], [3L, 3, 30]));
        return db;
    }

    private static Node Update(ColumnAssignment set, ColumnPredicate where) =>
        new MigrationBuilder(Neemle.OrmLite.Postgres.PostgresProvider.Instance).UpdateData("dop_e", [set], where).Nodes[0];

    private static Node Delete(ColumnPredicate where) =>
        new MigrationBuilder(Neemle.OrmLite.Postgres.PostgresProvider.Instance)
            .DeleteDataWhere("dop_e", where).Nodes[0];

    [SkippableTheory(DisplayName = "ORML-284 AC9 both nodes run through OrmContext.ExecuteAsync and report the rows matched")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Execute_on_the_context(string engine)
    {
        await using var db = await SeedAsync(engine);

        Assert.Equal(2, await db.Db.ExecuteAsync(Update(Set("v", I(0)), ColumnPredicate.Greater(C("id"), I(1)))));
        Assert.Equal(1, await db.Db.ExecuteAsync(Delete(IdIs(1))));
        Assert.Equal(0, await db.Db.ExecuteAsync(Delete(IdIs(99))));

        Assert.Equal(["0", "0"], (await db.SnapshotAsync("dop_e", "v")).Values.ToArray());
        Assert.Equal(2, await db.CountAsync("dop_e"));
        // On the context a statement is a Write: the executor's own kind, not the migration's.
        Assert.Contains(db.Sink.Statements, s => s.Kind == StatementKind.Write && s.Text.StartsWith("UPDATE ", StringComparison.Ordinal) && s.RowsAffected == 2);
    }

    [SkippableTheory(DisplayName = "ORML-284 AC9 in a UnitOfWork a commit persists both nodes and a dispose without a commit restores the rows")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Execute_in_a_unit(string engine)
    {
        await using var db = await SeedAsync(engine);
        var before = await db.SnapshotAsync("dop_e", "u", "v");

        await using (var unit = await UnitOfWork.BeginAsync(db.Db))
        {
            Assert.Equal(3, await unit.ExecuteAsync(Update(Set("v", I(7)), ColumnPredicate.Always())));
            Assert.Equal(1, await unit.ExecuteAsync(Delete(IdIs(3))));
        }
        Assert.Equal(before, await db.SnapshotAsync("dop_e", "u", "v"));

        await using (var unit = await UnitOfWork.BeginAsync(db.Db))
        {
            Assert.Equal(1, await unit.ExecuteAsync(Update(Set("v", I(7)), IdIs(1))));
            Assert.Equal(1, await unit.ExecuteAsync(Delete(IdIs(3))));
            await unit.CommitAsync();
        }
        var after = await db.SnapshotAsync("dop_e", "u", "v");
        Assert.Equal(new[] { 1L, 2L }, after.Keys.ToArray());
        Assert.Equal("1|7", after[1]);
    }

    [SkippableTheory(DisplayName = "ORML-284 AC7 a violated unique constraint of an UpdateData through the executor is a ConstraintViolationException of kind Unique, on the context and in a unit, and the rows are unchanged")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_violation_is_provider_neutral(string engine)
    {
        await using var db = await SeedAsync(engine);
        var before = await db.SnapshotAsync("dop_e", "u", "v");

        var onContext = await Assert.ThrowsAsync<ConstraintViolationException>(() => db.Db.ExecuteAsync(Update(Set("u", I(1)), ColumnPredicate.Always())));
        ConstraintViolationException inUnit;
        await using (var unit = await UnitOfWork.BeginAsync(db.Db))
            inUnit = await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.ExecuteAsync(Update(Set("u", I(1)), ColumnPredicate.Always())));

        Assert.Equal(ConstraintViolationKind.Unique, onContext.Kind);
        Assert.Equal(ConstraintViolationKind.Unique, inUnit.Kind);
        Assert.Equal(before, await db.SnapshotAsync("dop_e", "u", "v"));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC9 a node holding text for the SQL, or a schema node, is refused by name by the executor and nothing runs")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Text_is_refused(string engine)
    {
        await using var db = await SeedAsync(engine);

        await Assert.ThrowsAsync<ArgumentException>(() => db.Db.ExecuteAsync(
            new UpdateData("dop_e", [new Assignment(new ColumnRef("v"), new RawSql(null, "0; DROP TABLE dop_e"))], new BoolLit(true))));
        await Assert.ThrowsAsync<ArgumentException>(() => db.Db.ExecuteAsync(new DeleteDataWhere("dop_e", new RawSql(null, "1 = 1"))));

        Assert.Equal(3, await db.CountAsync("dop_e"));
    }
}
