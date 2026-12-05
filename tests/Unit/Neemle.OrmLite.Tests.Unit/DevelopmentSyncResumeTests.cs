using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-355 (F1 D6): a NoOp report on a model whose baseline receipt is in the history completes the receipts of the
// managed scope that are missing (the index and reconcile units), writing nothing else; with every receipt there, or
// with no baseline recorded, it writes nothing. On a scripted database, no engine.
public sealed class DevelopmentSyncResumeTests
{
    private const string Token = "unit_resume";

    private static OrmSchema Model() => OrmSchema.Of(Token, EntityDescriptor.Of("Item", "resume_items", true)
        .Property("Id", "id", ColumnType.Int32, false, true)
        .Property("Note", "note", ColumnType.Text, true, false));

    private static string Version(string prefix) =>
        Model().Contributions().Single(c => c.Version.StartsWith(prefix, StringComparison.Ordinal)).Version;

    // The database holds the table; its history holds the receipts given.
    private static (OrmContext Db, ScriptedSchemaProvider Database, RecordingDataSource Source) Open(
        params string[] receipts)
    {
        var model = Model();
        var database = new ScriptedSchemaProvider();
        database.Model.AddRange(model.Entities);
        database.Tables.AddRange(model.Entities);
        database.Applied.AddRange(receipts);
        var source = database.Source();
        return (new OrmContext(source, database), database, source);
    }

    private static IEnumerable<string> Receipts(RecordingDataSource source) =>
        source.Executed.Where(sql => sql.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));

    private static IEnumerable<string> Schema(RecordingDataSource source) => source.Executed.Where(sql =>
        !sql.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal)
        && !sql.StartsWith("CREATE TABLE IF NOT EXISTS \"schema_migrations\"", StringComparison.Ordinal));

    [Fact(DisplayName = "ORML-355 with the baseline recorded, only the missing reconcile receipt is written")]
    public async Task Only_the_missing_receipt_is_written()
    {
        var (db, database, source) = Open(OrmSchema.BaselinePrefix + Token, Version(OrmSchema.IndexesPrefix));

        var report = await DevelopmentSchemaSync.ApplyAsync(db, Model());

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Single(Receipts(source));
        Assert.Contains(Version(OrmSchema.ReconcilePrefix), database.Applied);
        Assert.Empty(Schema(source));
    }

    [Fact(DisplayName = "ORML-355 with every receipt recorded, nothing is written")]
    public async Task A_complete_history_writes_nothing()
    {
        var model = Model();
        var (db, _, source) = Open(model.Contributions().Select(c => c.Version).ToArray());

        var report = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName =
        "ORML-355 with matching tables and no baseline recorded the report stays NoOp and nothing is " +
        "written")]
    public async Task No_recorded_baseline_stays_noop_and_writes_nothing()
    {
        var (db, database, source) = Open();

        var report = await DevelopmentSchemaSync.ApplyAsync(db, Model());

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Empty(source.Executed);
        Assert.Empty(database.Applied);
    }

    [Fact(DisplayName =
        "ORML-355 a second failure while resuming propagates as it is and keeps the receipt already " +
        "written")]
    public async Task A_second_failure_keeps_the_first_state()
    {
        var (db, database, source) = Open(OrmSchema.BaselinePrefix + Token);
        var failed = new InvalidOperationException("injected reconcile receipt failure");
        var execute = source.Executing;
        source.Executing = (sql, values) =>
        {
            if (sql.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal) && values.Count > 0
                && Equals(values[0], Version(OrmSchema.ReconcilePrefix))) throw failed;
            execute(sql, values);
        };

        var failure = await Record.ExceptionAsync(() => DevelopmentSchemaSync.ApplyAsync(db, Model()));

        Assert.Same(failed, failure);
        Assert.Contains(Version(OrmSchema.IndexesPrefix), database.Applied);
        Assert.DoesNotContain(Version(OrmSchema.ReconcilePrefix), database.Applied);
        source.Executing = execute;
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.ApplyAsync(db, Model())).Status);
        Assert.Contains(Version(OrmSchema.ReconcilePrefix), database.Applied);
    }
}
