using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-354 (F1 D5): the baseline-absent route creates its tables strictly. The statement it runs for a table has no
// IF NOT EXISTS, so a table that appeared between observation and apply makes the database refuse the create; the
// receipt follows the create inside the same unit, and a failing create records nothing. On a scripted database, no
// engine.
public sealed class DevelopmentSyncStrictBaselineTests
{
    private const string Token = "unit_strict";

    private static OrmSchema Model() => OrmSchema.Of(Token, EntityDescriptor.Of("Item", "strict_items", true)
        .Property("Id", "id", ColumnType.Int32, false, true)
        .Property("Note", "note", ColumnType.Text, true, false));

    private static (OrmContext Db, ScriptedSchemaProvider Database, RecordingDataSource Source) Open(OrmSchema model)
    {
        var database = new ScriptedSchemaProvider();
        database.Model.AddRange(model.Entities);
        var source = database.Source();
        return (new OrmContext(source, database), database, source);
    }

    [Fact(DisplayName = "ORML-354 the create the baseline route runs has no IF NOT EXISTS, and the receipt follows it")]
    public async Task The_baseline_create_is_strict_and_its_receipt_follows()
    {
        var model = Model();
        var (db, database, source) = Open(model);

        await DevelopmentSchemaSync.ApplyAsync(db, model);

        var create = source.Executed.FindIndex(
            sql => sql.StartsWith("CREATE TABLE \"strict_items\"", StringComparison.Ordinal));
        var receipt = source.Executed.FindIndex(
            sql => sql.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
        Assert.True(create >= 0, string.Join("\n", source.Executed));
        Assert.DoesNotContain("IF NOT EXISTS", source.Executed[create], StringComparison.OrdinalIgnoreCase);
        Assert.True(receipt > create, "the receipt must follow the create");
        Assert.Contains(OrmSchema.BaselinePrefix + Token, database.Applied);
    }

    [Fact(DisplayName =
        "ORML-354 a create the database refuses leaves no table and no receipt, and the error is the " +
        "database's own")]
    public async Task A_refused_create_records_nothing()
    {
        var model = Model();
        var (db, database, source) = Open(model);
        var refused = new InvalidOperationException("table strict_items already exists");
        var execute = source.Executing;
        source.Executing = (sql, values) =>
        {
            if (sql.StartsWith("CREATE TABLE \"strict_items\"", StringComparison.Ordinal)) throw refused;
            execute(sql, values);
        };

        var failure = await Record.ExceptionAsync(() => DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Same(refused, failure);
        Assert.Empty(database.Tables);
        Assert.DoesNotContain(database.Applied, v => v.StartsWith(OrmSchema.BaselinePrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(source.Executed,
            sql => sql.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal)
                && sql.Contains("baseline", StringComparison.Ordinal));
    }
}
