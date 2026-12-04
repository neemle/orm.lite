using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Markers = Neemle.OrmLite.Db;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-312 on a real engine, ONE scenario for SQLite and PostgreSQL: the indexes a migration writes with
// IndexTerm.CustomFieldOf (text, number, flag and a unique one) over a table with a real custom fields column are created
// by a run, listed in the engine's catalog, USED by the ORML-311 marker read for an equality and a range, enforce
// uniqueness, and are dropped by the derived Down. An instant field is refused by name on PostgreSQL before any statement
// and indexed and used on SQLite. A reconcile of a custom field term creates, keeps and replaces it. The engine class
// passes in only what differs: the source, the provider and whether the engine is SQLite.
internal sealed class CustomFieldIndexScenario(DbDataSource source, ISqlProvider provider, bool sqlite)
{
    private sealed class CfDoc
    {
        public long Id { get; set; }

        public CustomFields Fields { get; set; } = new();
    }

    private static readonly EntityDescriptor Entity = EntityDescriptor.Of("CfDoc", "cf_docs", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Fields", "fields", ColumnType.Json, false, false)
        .JsonColumn("Fields", CustomFields.Writer);

    static CustomFieldIndexScenario() => OrmMeta.Register<CfDoc>(Entity);

    private sealed class DocsTable : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateTable("cf_docs", t => t
            .Column("id", ColumnType.Int64, false, true)
            .Column("fields", ColumnType.Json, false));
    }

    private sealed class Indexes : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateIndex("ix_cf_name", "cf_docs", IndexTerm.CustomFieldOf<string>(Entity, "name"))
            .CreateIndex("ix_cf_age", "cf_docs", IndexTerm.CustomFieldOf<int>(Entity, "age"))
            .CreateIndex("ix_cf_vip", "cf_docs", IndexTerm.CustomFieldOf<bool>(Entity, "vip"))
            .CreateUniqueIndex("ux_cf_code", "cf_docs", IndexTerm.CustomFieldOf<string>(Entity, "code"));
    }

    private sealed class InstantIndex : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("cf_marker", t => t.Column("fields", ColumnType.Json, false))
            .CreateIndex("ix_cf_at", "cf_marker", IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "at"));
    }

    private sealed class InstantOnDocs : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateIndex("ix_cf_at", "cf_docs", IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "at"));
    }

    private static readonly MigrationContribution Table =
        MigrationContribution.For<DocsTable>("0001_docs", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution IndexUnit =
        MigrationContribution.For<Indexes>("0002_indexes", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution InstantRefused =
        MigrationContribution.For<InstantIndex>("0003_instant_refused", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution InstantUnit =
        MigrationContribution.For<InstantOnDocs>("0003_instant", Reversibility.Reversible, overridesDown: false);

    private static readonly DateTimeOffset Cutoff = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] Names = ["ix_cf_name", "ix_cf_age", "ix_cf_vip", "ux_cf_code"];

    private readonly JsonKeyIndexScenario _catalog = new(source, provider, sqlite);

    private Query<CfDoc> Docs() => new(new OrmContext(source, provider), _ => new CfDoc());

    public async Task RunAsync()
    {
        await MigrationRunner.RunAsync(source, provider, [Table]);
        await InsertAsync(1, """{"name":"ann","age":30,"vip":true,"code":"c1","at":"2026-01-02T03:04:05Z"}""");
        await InsertAsync(2, """{"name":"bob","age":25,"vip":false,"code":"c2"}""");
        await InsertAsync(3, """{"name":"cyd","age":41,"vip":true,"code":"c3","at":"2027-01-02T03:04:05+02:00"}""");
        await InsertAsync(4, """{"name":5,"age":"x","vip":"yes","code":7}""");
        await InsertAsync(5, "{}");

        await MigrationRunner.RunAsync(source, provider, [Table, IndexUnit]);

        await AssertListedAsync();
        await AssertUsedAsync();
        await AssertUniqueAsync();
        await AssertInstantAsync();

        await MigrationRunner.RevertAsync(source, provider, IndexUnit);
        foreach (var name in Names) Assert.Null(await _catalog.DefinitionAsync(name));
    }

    // The engine's own text of each index holds the typed read of the field: the CASE of PostgreSQL with the Text collation,
    // or the deterministic connection function of SQLite, and the name as a literal.
    private async Task AssertListedAsync()
    {
        foreach (var name in Names) Assert.NotNull(await _catalog.DefinitionAsync(name));
        var text = (await _catalog.DefinitionAsync("ix_cf_name"))!;
        Assert.Contains("'name'", text, StringComparison.Ordinal);
        if (sqlite)
        {
            Assert.Contains("orm_json_field", text, StringComparison.Ordinal);
            Assert.Contains("'text'", text, StringComparison.Ordinal);
            Assert.Contains("'number'", (await _catalog.DefinitionAsync("ix_cf_age"))!, StringComparison.Ordinal);
            Assert.Contains("'boolean'", (await _catalog.DefinitionAsync("ix_cf_vip"))!, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("jsonb_typeof", text, StringComparison.Ordinal);
            Assert.Contains("COLLATE \"C\"", text, StringComparison.Ordinal);
            Assert.Contains("::numeric", (await _catalog.DefinitionAsync("ix_cf_age"))!, StringComparison.Ordinal);
            Assert.Contains("::boolean", (await _catalog.DefinitionAsync("ix_cf_vip"))!, StringComparison.Ordinal);
        }
    }

    // The marker read of ORML-311 is planned over the index for an equality and for a range, and answers the same rows.
    private async Task AssertUsedAsync()
    {
        var byName = Docs().Where(d => Markers.CustomField<string>(d.Fields, "name") == "ann");
        var byAge = Docs().Where(d => Markers.CustomField<int>(d.Fields, "age") >= 30);
        var byFlag = Docs().Where(d => Markers.CustomField<bool>(d.Fields, "vip") == true);

        await AssertPlanUsesAsync("ix_cf_name", byName.CompileSelect());
        await AssertPlanUsesAsync("ix_cf_age", byAge.CompileSelect());
        await AssertPlanUsesAsync("ix_cf_vip", byFlag.CompileSelect());
        Assert.Equal(1L, await byName.CountAsync());
        Assert.Equal(2L, await byAge.CountAsync());
        Assert.Equal(2L, await byFlag.CountAsync());
    }

    // The plan names the index; on PostgreSQL it also holds an Index Cond, the predicate matched to the index expression (a plan
    // that merely scans the whole index for its order names the index too, without one). SQLite's plan line is SEARCH ... USING INDEX.
    private async Task AssertPlanUsesAsync(string index, Statement statement)
    {
        var plan = await PlanAsync(statement);

        Assert.Contains(index, plan, StringComparison.Ordinal);
        if (!sqlite) Assert.Contains("Index Cond", plan, StringComparison.Ordinal);
    }

    private async Task AssertUniqueAsync()
    {
        await InsertAsync(10, """{"code":"fresh"}""");
        await InsertAsync(11, """{"name":"no code"}""");
        await InsertAsync(12, """{"code":8}""");

        await Assert.ThrowsAnyAsync<DbException>(() => InsertAsync(13, """{"code":"c1"}"""));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM cf_docs WHERE id = 13"));
        await DeleteAsync(10, 11, 12);
    }

    private async Task AssertInstantAsync()
    {
        if (sqlite)
        {
            await MigrationRunner.RunAsync(source, provider, [Table, IndexUnit, InstantUnit]);

            Assert.Contains("'instant'", (await _catalog.DefinitionAsync("ix_cf_at"))!, StringComparison.Ordinal);
            var later = Docs().Where(d => Markers.CustomField<DateTimeOffset>(d.Fields, "at") > Cutoff);
            await AssertPlanUsesAsync("ix_cf_at", later.CompileSelect());
            Assert.Equal(1L, await later.CountAsync());
            await MigrationRunner.RevertAsync(source, provider, InstantUnit);
            Assert.Null(await _catalog.DefinitionAsync("ix_cf_at"));
            return;
        }
        // PostgreSQL reads an instant with a stable cast, which an index expression cannot hold: the unit is refused by
        // name before any statement of it runs, so the table it would have created is absent and no history row is written.
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [Table, IndexUnit, InstantRefused]));

        var error = Assert.IsType<CapabilityNotSupportedException>(refusal);
        Assert.Equal(Capability.TypedJsonKeyIndex, error.Capability);
        Assert.Contains("ix_cf_at", error.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0003_instant_refused'"));
        Assert.NotNull(await Record.ExceptionAsync(() => ScalarAsync("SELECT count(*) FROM cf_marker")));
        Assert.Null(await _catalog.DefinitionAsync("ix_cf_at"));
    }

    // Reconcile: the first run creates the index of a custom field term, a second run keeps it, and another field or another
    // read kind of the same name and table is drift and is replaced. Run on a table of its own so the history is its own.
    public async Task ReconcileAsync()
    {
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("cf_rec", [new ColumnDef("fields", new TypeRef(ColumnType.Json))])]);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(IndexTerm.CustomFieldOf<string>(Entity, "first"))]);
        var created = await RecDefinitionAsync();
        Assert.NotNull(created);
        Assert.Contains("'first'", created, StringComparison.Ordinal);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(IndexTerm.CustomFieldOf<string>(Entity, "first"))]);
        Assert.Equal(created, await RecDefinitionAsync());

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(IndexTerm.CustomFieldOf<string>(Entity, "second"))]);
        var renamed = await RecDefinitionAsync();
        Assert.NotEqual(created, renamed);
        Assert.Contains("'second'", renamed, StringComparison.Ordinal);
        Assert.DoesNotContain("'first'", renamed, StringComparison.Ordinal);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(IndexTerm.CustomFieldOf<int>(Entity, "second"))]);
        var retyped = await RecDefinitionAsync();
        Assert.NotEqual(renamed, retyped);
        Assert.Contains(sqlite ? "'number'" : "::numeric", retyped, StringComparison.Ordinal);
    }

    private static ReconcileIndexes Reconcile(IndexTerm term) =>
        new([new ReconcileIndex(
            new CreateIndex("ix_cf_rec", "cf_rec", NodeList.Of([term.ToNode()])),
            NodeList.Of([new ColumnRef("fields")]))]);

    private async Task<string?> RecDefinitionAsync() => await _catalog.DefinitionAsync("ix_cf_rec");

    // The plan of a compiled marker read with its parameters bound: SQLite's EXPLAIN QUERY PLAN, and on PostgreSQL the plan with
    // sequential scans switched off in this session only (a small table would otherwise be scanned whatever indexes it has).
    private async Task<string> PlanAsync(Statement statement)
    {
        await using var connection = await source.OpenConnectionAsync();
        if (!sqlite)
        {
            await using var off = connection.CreateCommand();
            off.CommandText = "SET enable_seqscan = off";
            await off.ExecuteNonQueryAsync();
        }
        await using var command = connection.CreateCommand();
        command.CommandText = (sqlite ? "EXPLAIN QUERY PLAN " : "EXPLAIN ") + statement.Text;
        foreach (var parameter in statement.Parameters)
        {
            var bound = command.CreateParameter();
            bound.ParameterName = "@" + parameter.Name;
            bound.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(bound);
        }
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(sqlite ? 3 : 0)).Append('\n');
        return plan.ToString();
    }

    private Task<long> ScalarAsync(string sql) => _catalog.ScalarAsync(sql);

    private async Task InsertAsync(long id, string json)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO cf_docs (id, fields) VALUES (" + id + ", '" + json.Replace("'", "''") + "')";
        await command.ExecuteNonQueryAsync();
    }

    private async Task DeleteAsync(params long[] ids)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM cf_docs WHERE id IN (" + string.Join(",", ids) + ")";
        await command.ExecuteNonQueryAsync();
    }
}
