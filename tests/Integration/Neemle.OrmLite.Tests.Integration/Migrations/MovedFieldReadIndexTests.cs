using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-412 S1.5 on real SQLite: the statement the library compiles for Db.MovedFieldEquals (and MovedFieldIsNull, the
// control) over a Jsonb column is planned onto the index IndexTerm.JsonKeyOf writes for the same key, a SEARCH and not a
// SCAN (SQLite matches a function-result index only when the comparand has no text affinity, so the library writes
// +CAST(@p AS text)), and the equality answers the same rows for a string, an int, a bool and a decimal value.
public sealed class MovedFieldReadIndexTests
{
    private sealed class MfDoc
    {
        public long Id { get; set; }

        public Jsonb? Doc { get; set; }
    }

    private static readonly EntityDescriptor Entity = EntityDescriptor.Of("MfDoc", "mf_docs", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Doc", "doc", ColumnType.Json, true, false);

    static MovedFieldReadIndexTests() => OrmMeta.Register<MfDoc>(Entity);

    private sealed class Schema : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("mf_docs", t => t.Column("id", ColumnType.Int64, false, true).Column("doc", ColumnType.Json))
            .CreateIndex("ix_mf_theme", "mf_docs", IndexTerm.JsonKeyOf("doc", "theme"))
            .CreateIndex("ix_mf_size", "mf_docs", IndexTerm.JsonKeyOf("doc", "size"))
            .CreateIndex("ix_mf_flag", "mf_docs", IndexTerm.JsonKeyOf("doc", "flag"))
            .CreateIndex("ix_mf_price", "mf_docs", IndexTerm.JsonKeyOf("doc", "price"));
    }

    private static readonly MovedFieldKey Theme = new("theme");

    private static readonly MovedFieldKey Size = new("size");

    private static readonly MovedFieldKey Flag = new("flag");

    private static readonly MovedFieldKey Price = new("price");

    [Fact(DisplayName = "S1.5 the library read of Db.MovedFieldEquals is a SEARCH over the JsonKeyOf index on SQLite, and so is MovedFieldIsNull")]
    public async Task The_library_read_is_planned_onto_the_index()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("moved_field_read.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.RunAsync(source, provider,
            [MigrationContribution.For<Schema>("0001_mf", Reversibility.Reversible, overridesDown: false)]);
        await InsertAsync(source, 1, """{"theme":"dark","size":5,"flag":true,"price":1.5}""");
        await InsertAsync(source, 2, """{"theme":"light","size":7,"flag":false,"price":2.5}""");
        await InsertAsync(source, 3, "{}");
        await InsertAsync(source, 4, """{"theme":""}""");
        Query<MfDoc> Docs() => new(new OrmContext(source, provider), _ => new MfDoc());

        var cases = new (string Index, Query<MfDoc> Read, long Rows)[]
        {
            ("ix_mf_theme", Docs().Where(d => Db.MovedFieldEquals(d.Doc, Theme, "dark")), 1),
            ("ix_mf_size", Docs().Where(d => Db.MovedFieldEquals(d.Doc, Size, 5)), 1),
            ("ix_mf_flag", Docs().Where(d => Db.MovedFieldEquals(d.Doc, Flag, true)), 1),
            ("ix_mf_price", Docs().Where(d => Db.MovedFieldEquals(d.Doc, Price, 1.5m)), 1),
            ("ix_mf_theme", Docs().Where(d => Db.MovedFieldEquals(d.Doc, Theme, "")), 1),
            ("ix_mf_theme", Docs().Where(d => Db.MovedFieldIsNull(d.Doc, Theme)), 1),
        };

        foreach (var (index, read, rows) in cases)
        {
            var statement = read.CompileSelect();
            var plan = await PlanAsync(source, statement);
            Assert.True(plan.Contains("SEARCH", StringComparison.Ordinal) && plan.Contains(index, StringComparison.Ordinal),
                statement.Text + "\n" + plan);
            Assert.Equal(rows, await read.CountAsync());
        }
        Assert.Contains("= +CAST(@p0 AS text)", cases[0].Read.CompileSelect().Text, StringComparison.Ordinal);

        // The control: the same statement without the plus is the scan, and answers the same rows, so the plus is what
        // gives the search and nothing else changed.
        var library = cases[0].Read.CompileSelect();
        var bare = library with { Text = library.Text.Replace("+CAST(", "CAST(", StringComparison.Ordinal) };
        var scan = await PlanAsync(source, bare);
        Assert.DoesNotContain("ix_mf_theme", scan, StringComparison.Ordinal);
        Assert.Contains("SCAN", scan, StringComparison.Ordinal);
        Assert.Equal(await cases[0].Read.CountAsync(), await CountAsync(source, bare));
    }

    private static async Task<long> CountAsync(DbDataSource source, Statement statement)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM (" + statement.Text + ")";
        foreach (var parameter in statement.Parameters)
        {
            var bound = command.CreateParameter();
            bound.ParameterName = "@" + parameter.Name;
            bound.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(bound);
        }
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string> PlanAsync(DbDataSource source, Statement statement)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + statement.Text;
        foreach (var parameter in statement.Parameters)
        {
            var bound = command.CreateParameter();
            bound.ParameterName = "@" + parameter.Name;
            bound.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(bound);
        }
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(3)).Append('\n');
        return plan.ToString();
    }

    private static async Task InsertAsync(DbDataSource source, long id, string json)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO mf_docs (id, doc) VALUES (" + id + ", '" + json.Replace("'", "''") + "')";
        await command.ExecuteNonQueryAsync();
    }
}
