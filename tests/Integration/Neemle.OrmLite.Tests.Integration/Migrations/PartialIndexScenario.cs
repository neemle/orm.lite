using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-279 on a real engine: the migrations a host writes with the builder's partial-index overloads, run by the
// runner, then read back through the engine's own catalog and its own uniqueness checks. The two engine classes pass
// in only what differs between them: how to connect, what a duplicate looks like, and where the catalog keeps an index.
internal sealed class PartialIndexScenario(
    DbDataSource source,
    ISqlProvider provider,
    Func<DbConnection> open,
    Func<Exception, bool> isDuplicate,
    string catalogQuery)
{
    private sealed class MembersTable : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateTable("members", t => t
            .Column("id", ColumnType.Int64, false, true)
            .Column("email", ColumnType.Text, false)
            .Column("status", ColumnType.Text, false)
            .Column("rank", ColumnType.Int32, false)
            .Column("active", ColumnType.Bool, false)
            .Column("deleted_at", ColumnType.Text));
    }

    private sealed class PartialIndexes : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateUniqueIndex("uq_members_email_live", "members", ["email"], IndexCondition.Null("deleted_at"))
            .CreateUniqueIndex(
                "uq_members_open_rank", "members", [IndexTerm.Asc("rank")],
                IndexCondition.Of("status", IndexFilterOp.Equal, "it's open"),
                IndexCondition.Of("active", IndexFilterOp.Equal, true))
            .CreateIndex("ix_members_big", "members", ["rank"], IndexCondition.Of("rank", IndexFilterOp.GreaterOrEqual, 10L))
            .CreateIndex(
                "ix_members_name", "members", [IndexTerm.LowerOf("email"), IndexTerm.Desc("rank")],
                IndexCondition.Of("active", IndexFilterOp.Equal, true));
    }

    // A filter that is empty is refused where the migration is written, so the unit never reaches the database.
    private sealed class EmptyFilter : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Int32))
            .CreateIndex("ix_marker", "marker", ["x"], Array.Empty<IndexCondition>());
    }

    // A condition with no column, or with an operator that is not one of the eight, is refused the same way, by the
    // index's name, instead of failing later at render or being written as another operator.
    private sealed class NoColumnCondition : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Int32))
            .CreateIndex("ix_no_column", "marker", ["x"], IndexCondition.NotNull("x"), default(IndexCondition));
    }

    private sealed class UndefinedOperator : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Int32))
            .CreateUniqueIndex("ix_bad_operator", "marker", [IndexTerm.Asc("x")], new IndexCondition("x", (IndexFilterOp)99, 1L));
    }

    // Text a SQL literal cannot carry (a NUL, half of a surrogate pair) in a condition's value is refused the same way:
    // by the index's name and the condition's position, before any statement of the unit runs.
    private sealed class NulText : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Int32))
            .CreateUniqueIndex("ix_nul", "marker", ["x"], IndexCondition.NotNull("x"), IndexCondition.Of("x", IndexFilterOp.Equal, "a\0b"));
    }

    private sealed class LoneHighSurrogateText : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Int32))
            .CreateIndex("ix_lone_high", "marker", [IndexTerm.Asc("x")], IndexCondition.Of("x", IndexFilterOp.Equal, "a\uD83Db"));
    }

    private sealed class LoneLowSurrogateText : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Int32))
            .CreateIndex("ix_lone_low", "marker", ["x"], IndexCondition.NotNull("x"), IndexCondition.Of("x", IndexFilterOp.NotEqual, "\uDE00"));
    }

    // The same text refused where seed data is written: InsertData shares the text-literal check of the filter, so a
    // lone surrogate in a row is refused by name at the call, before any statement of the unit runs.
    private sealed class LoneSurrogateRow : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Text))
            .InsertData("marker", ["x"], ["ok"], ["a\uDE00b"]);
    }

    private static readonly MigrationContribution Table =
        MigrationContribution.For<MembersTable>("0001_members", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution Indexes =
        MigrationContribution.For<PartialIndexes>("0002_partial_indexes", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution Refused =
        MigrationContribution.For<EmptyFilter>("0003_refused", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution NoColumn =
        MigrationContribution.For<NoColumnCondition>("0004_no_column", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution BadOperator =
        MigrationContribution.For<UndefinedOperator>("0005_bad_operator", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution NulFilter =
        MigrationContribution.For<NulText>("0006_nul_text", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution LoneHighFilter =
        MigrationContribution.For<LoneHighSurrogateText>("0007_lone_high", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution LoneLowFilter =
        MigrationContribution.For<LoneLowSurrogateText>("0008_lone_low", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution LoneRow =
        MigrationContribution.For<LoneSurrogateRow>("0009_lone_row", Reversibility.Reversible, overridesDown: false);

    public async Task RunAsync()
    {
        await MigrationRunner.RunAsync(source, provider, [Table, Indexes]);

        await AssertCatalogAsync();
        await AssertUniqueInsideTheFilterAsync();
        await AssertUniqueOnTermsAsync();
        await AssertEmptyFilterRefusedAsync();
        await AssertBadConditionRefusedAsync(NoColumn, "ix_no_column", "Condition 2 ");
        await AssertBadConditionRefusedAsync(BadOperator, "ix_bad_operator", "undefined operator 99");
        await AssertBadConditionRefusedAsync(NulFilter, "ix_nul", "Condition 2 ", "a NUL character (U+0000)");
        await AssertBadConditionRefusedAsync(LoneHighFilter, "ix_lone_high", "Condition 1 ", "a lone surrogate");
        await AssertBadConditionRefusedAsync(LoneLowFilter, "ix_lone_low", "Condition 2 ", "a lone surrogate");
        await AssertLoneSurrogateRowRefusedAsync();

        await MigrationRunner.RevertAsync(source, provider, Indexes);

        await AssertDroppedAsync();
    }

    private async Task AssertCatalogAsync()
    {
        var live = await DefinitionAsync("uq_members_email_live");
        Assert.NotNull(live);
        Assert.Contains("deleted_at", live);
        Assert.Contains("WHERE", live, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UNIQUE", live, StringComparison.OrdinalIgnoreCase);

        var open = await DefinitionAsync("uq_members_open_rank");
        Assert.Contains("it''s open", open);
        Assert.Contains("active", open);

        var big = await DefinitionAsync("ix_members_big");
        Assert.NotNull(big);
        Assert.Contains("rank", big);
        Assert.DoesNotContain("UNIQUE", big, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", big, StringComparison.OrdinalIgnoreCase);

        var name = await DefinitionAsync("ix_members_name");
        Assert.NotNull(name);
        Assert.Contains("lower", name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DESC", name, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UNIQUE", name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", name, StringComparison.OrdinalIgnoreCase);
    }

    // AC3: a duplicate inside the filter is refused, a duplicate outside it is accepted.
    private async Task AssertUniqueInsideTheFilterAsync()
    {
        await InsertAsync(1, "a@example.test", "closed", 1, false, null);

        await AssertDuplicateAsync(() => InsertAsync(2, "a@example.test", "closed", 2, false, null));

        await InsertAsync(3, "a@example.test", "closed", 3, false, "2026-01-01");
        await InsertAsync(4, "a@example.test", "closed", 4, false, "2026-01-02");
        await InsertAsync(5, "b@example.test", "closed", 5, false, null);

        Assert.Equal(4L, await CountAsync("SELECT count(*) FROM members"));
    }

    private async Task AssertUniqueOnTermsAsync()
    {
        await InsertAsync(10, "c@example.test", "it's open", 7, true, null);

        await AssertDuplicateAsync(() => InsertAsync(11, "d@example.test", "it's open", 7, true, null));

        await InsertAsync(12, "e@example.test", "closed", 7, true, null);
        await InsertAsync(13, "f@example.test", "it's open", 7, false, null);
        await InsertAsync(14, "g@example.test", "it's open", 8, true, null);
    }

    private async Task AssertDuplicateAsync(Func<Task> insert)
    {
        var refusal = await Record.ExceptionAsync(insert);
        Assert.True(refusal is not null && isDuplicate(refusal), "the engine did not refuse the duplicate: " + refusal);
    }

    private async Task AssertEmptyFilterRefusedAsync()
    {
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [Table, Indexes, Refused]));

        Assert.Equal("filter", Assert.IsType<ArgumentException>(refusal).ParamName);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '0003_refused'"));
        Assert.NotNull(await Record.ExceptionAsync(() => CountAsync("SELECT count(*) FROM marker")));
    }

    private async Task AssertBadConditionRefusedAsync(MigrationContribution refused, string index, params string[] details)
    {
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [Table, Indexes, refused]));

        var error = Assert.IsType<ArgumentException>(refusal);
        Assert.Equal("filter", error.ParamName);
        Assert.Contains("'" + index + "'", error.Message);
        foreach (var detail in details) Assert.Contains(detail, error.Message);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '" + refused.Version + "'"));
        Assert.NotNull(await Record.ExceptionAsync(() => CountAsync("SELECT count(*) FROM marker")));
    }

    private async Task AssertLoneSurrogateRowRefusedAsync()
    {
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [Table, Indexes, LoneRow]));

        var error = Assert.IsType<ArgumentException>(refusal);
        Assert.Equal("value", error.ParamName);
        Assert.Contains("lone surrogate", error.Message);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '0009_lone_row'"));
        Assert.NotNull(await Record.ExceptionAsync(() => CountAsync("SELECT count(*) FROM marker")));
    }

    // The derived inverse of a partial CreateIndex is DropIndex: after the revert the duplicates are accepted.
    private async Task AssertDroppedAsync()
    {
        Assert.Null(await DefinitionAsync("uq_members_email_live"));
        Assert.Null(await DefinitionAsync("uq_members_open_rank"));
        Assert.Null(await DefinitionAsync("ix_members_big"));
        Assert.Null(await DefinitionAsync("ix_members_name"));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '0002_partial_indexes'"));

        await InsertAsync(20, "a@example.test", "closed", 20, false, null);
    }

    private async Task InsertAsync(long id, string email, string status, int rank, bool active, string? deletedAt)
    {
        await using var connection = open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"INSERT INTO members (id, email, status, rank, active, deleted_at) VALUES ({id}, '{email}', '{status.Replace("'", "''")}', {rank}, {(active ? "true" : "false")}, "
            + (deletedAt is null ? "NULL" : $"'{deletedAt}'") + ")";
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task<string?> DefinitionAsync(string index)
    {
        await using var connection = open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = string.Format(System.Globalization.CultureInfo.InvariantCulture, catalogQuery, index);
        return (await command.ExecuteScalarAsync()) as string;
    }
}
