using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// ORML-280 AC4 on a real engine: a predicate placed in CreateIndex.Where builds the index the converted IndexCondition
// builds (the same catalog definition, bar the name), a unique partial index over a predicate that no IndexCondition can
// say behaves as the engine's partial unique index does, and the terms an engine cannot hold in an index predicate are
// refused by the engine, not rewritten.
internal sealed class ColumnExpressionIndexScenario(
    OrmContext db,
    string engine,
    Func<Exception, bool> isDuplicate,
    string catalogQuery)
{
    private sealed class Table : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("ci_rows", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("email", ColumnType.Text, false)
                .Column("rank", ColumnType.Int32, false)
                .Column("active", ColumnType.Bool, false)
                .JsonbColumn("doc"));
    }

    // The same filter, written once as an IndexCondition and once as a predicate through the node-level door.
    private sealed class Pair : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateIndex("ix_from_condition", "ci_rows", ["rank"], IndexCondition.Of("active", IndexFilterOp.Equal, true))
            .Add(new CreateIndex(
                "ix_from_predicate",
                "ci_rows",
                NodeList.Of([new ColumnRef("rank")]),
                false,
                new Where(NodeList.Of([((ColumnPredicate)IndexCondition.Of("active", IndexFilterOp.Equal, true)).ToNode()]))));
    }

    // A filter no IndexCondition can say: a function of a column, an and, and a comparison with a flag.
    private sealed class Unique : Migration
    {
        public override void Up(MigrationBuilder b) => b.Add(new CreateIndex(
            "uq_live_email",
            "ci_rows",
            NodeList.Of([new ColumnRef("email")]),
            true,
            new Where(NodeList.Of([ColumnPredicate.And(
                ColumnPredicate.Equal(ColumnValue.Column("active"), ColumnValue.Bool(true)),
                ColumnPredicate.Greater(ColumnValue.Length(ColumnValue.Column("email")), ColumnValue.Integer(0))).ToNode()]))));
    }

    private sealed class TextKey : Migration
    {
        public override void Up(MigrationBuilder b) => b.Add(new CreateIndex(
            "ix_json_text", "ci_rows", NodeList.Of([new ColumnRef("rank")]), false,
            new Where(NodeList.Of([ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("k")), ColumnValue.Text("x")).ToNode()]))));
    }

    private sealed class NowKey : Migration
    {
        public override void Up(MigrationBuilder b) => b.Add(new CreateIndex(
            "ix_now", "ci_rows", NodeList.Of([new ColumnRef("rank")]), false,
            new Where(NodeList.Of([ColumnPredicate.Less(ColumnValue.Timestamp(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)), ColumnValue.Now()).ToNode()]))));
    }

    private sealed class NumberKey : Migration
    {
        public override void Up(MigrationBuilder b) => b.Add(new CreateIndex(
            "ix_json_number", "ci_rows", NodeList.Of([new ColumnRef("rank")]), false,
            new Where(NodeList.Of([ColumnPredicate.Greater(ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number), ColumnValue.Integer(1)).ToNode()]))));
    }

    private sealed class DecimalKey : Migration
    {
        public override void Up(MigrationBuilder b) => b.Add(new CreateIndex(
            "ix_decimal", "ci_rows", NodeList.Of([new ColumnRef("rank")]), false,
            new Where(NodeList.Of([ColumnPredicate.Less(ColumnValue.Column("rank"), ColumnValue.Decimal(9.5m)).ToNode()]))));
    }

    private static MigrationContribution Of<T>(string version) where T : Migration, new() =>
        MigrationContribution.For<T>(version, Reversibility.Reversible, overridesDown: false);

    public async Task RunAsync()
    {
        var table = Of<Table>("0001_ci_rows");
        var pair = Of<Pair>("0002_pair");
        var unique = Of<Unique>("0003_unique");
        await MigrationRunner.RunAsync(db.DataSource, db.Provider, [table, pair, unique]);

        await AssertSameDefinitionAsync();
        await AssertUniqueAsync();

        await AssertAcceptedAsync<TextKey>("0004_text", "ix_json_text");
        await AssertAcceptedAsync<DecimalKey>("0005_decimal", "ix_decimal");
        await RecordNowAndNumberAsync();

        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, unique);
        Assert.Null(await DefinitionAsync("uq_live_email"));
    }

    private async Task AssertSameDefinitionAsync()
    {
        var condition = await DefinitionAsync("ix_from_condition");
        var predicate = await DefinitionAsync("ix_from_predicate");

        Assert.NotNull(condition);
        Assert.NotNull(predicate);
        Assert.Equal(condition!.Replace("ix_from_condition", "ix", StringComparison.Ordinal), predicate!.Replace("ix_from_predicate", "ix", StringComparison.Ordinal));
        Assert.Contains("WHERE", condition, StringComparison.OrdinalIgnoreCase);
    }

    private async Task AssertUniqueAsync()
    {
        await InsertAsync(1, "a@example.test", true);
        var duplicate = await Record.ExceptionAsync(() => InsertAsync(2, "a@example.test", true));
        Assert.True(duplicate is not null && isDuplicate(duplicate), engine + ": the engine did not refuse the duplicate: " + duplicate);

        await InsertAsync(3, "a@example.test", false);
        await InsertAsync(4, "", true);
        await InsertAsync(5, "", true);
        await InsertAsync(6, "b@example.test", true);
    }

    private async Task AssertAcceptedAsync<T>(string version, string index) where T : Migration, new()
    {
        await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Of<T>(version)]);
        Assert.NotNull(await DefinitionAsync(index));
    }

    // Q3 and Q10, recorded: what each engine does with a term the library renders but the engine may not hold in an index
    // predicate. The library does not rewrite either; the engine's refusal is the answer and nothing of the unit is kept.
    // The current moment is refused by both (SQLite: non-deterministic; PostgreSQL: not immutable). A JSON member read in
    // number order is refused by PostgreSQL (its input check is stable, not immutable) and accepted by SQLite.
    private async Task RecordNowAndNumberAsync()
    {
        var now = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(db.DataSource, db.Provider, [Of<NowKey>("0006_now")]));
        Assert.NotNull(now);
        Assert.Contains(engine == "sqlite" ? "non-deterministic" : "IMMUTABLE", now.Message, StringComparison.Ordinal);
        Assert.Null(await DefinitionAsync("ix_now"));

        var number = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(db.DataSource, db.Provider, [Of<NumberKey>("0007_number")]));
        if (engine == "sqlite")
        {
            Assert.Null(number);
            Assert.NotNull(await DefinitionAsync("ix_json_number"));
        }
        else
        {
            Assert.NotNull(number);
            Assert.Contains("IMMUTABLE", number.Message, StringComparison.Ordinal);
            Assert.Null(await DefinitionAsync("ix_json_number"));
        }
    }

    private async Task InsertAsync(long id, string email, bool active)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"INSERT INTO ci_rows (id, email, rank, active) VALUES ({id}, '{email}', {id}, {(active ? "true" : "false")})";
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> DefinitionAsync(string index)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = string.Format(System.Globalization.CultureInfo.InvariantCulture, catalogQuery, index);
        return (await command.ExecuteScalarAsync()) as string;
    }
}
