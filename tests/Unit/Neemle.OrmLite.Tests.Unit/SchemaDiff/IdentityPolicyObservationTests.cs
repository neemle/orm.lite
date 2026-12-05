using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-255 (fresh §803 pass 3 P3-F3): PostgreSQL's observer reads the identity policy (generation mode and sequence
/// options) of a generated-key table. The baseline's policy keeps the identity's stamp and re-diffs to NoOp; any other
/// is reported as identity-policy and needs a manual review. The catalog answers come from a scripted database.
/// </summary>
public sealed class IdentityPolicyObservationTests
{
    private sealed class Transaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.RepeatableRead;

        protected override DbConnection DbConnection => connection;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }

    // The scripted database, with transactions (the observer reads inside a read-only one).
    private sealed class Connection(FakeDatabase store) : DbConnection
    {
        private readonly FakeConnection _inner = new(store);

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "fake";

        public override string Database => "fake";

        public override string DataSource => "fake";

        public override string ServerVersion => "190000";

        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close()
        {
        }

        public override void Open()
        {
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new Transaction(this);

        protected override DbCommand CreateDbCommand() => _inner.CreateCommand();
    }

    private static EntityDescriptor Entity(string table, bool generated)
    {
        var entity = EntityDescriptor.Of("E" + table, table, true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, true, false);
        return generated ? entity.GeneratedKey() : entity;
    }

    private static readonly SchemaDiffTarget Target = new(
        OrmSchema.Of("unit_sd", Entity("items", true), Entity("plain_items", false)), "unit-v1",
        new("unit-scope", "public", ["items", "plain_items"]), new(8, 40, 400, 20, 500));

    private static DataTable Columns(bool identity) => FakeDatabase.Rows(
        [("attname", "id"), ("type", "bigint"), ("nullable", false), ("key", 1), ("default", null), ("generated", false),
            ("identity", identity), ("collation", null)],
        [("attname", "note"), ("type", "text"), ("nullable", true), ("key", 0), ("default", null), ("generated", false),
            ("identity", false), ("collation", null)]);

    private static FakeDatabase Table(FakeDatabase store, long relation, bool identity, params object?[][] inventory)
    {
        store.Answer(FakeDatabase.Rows([("nspname", "public")]))
            .Answer(FakeDatabase.Rows([("oid", relation), ("relkind", "r"), ("relpersistence", "p"),
                ("relispartition", false), ("relrowsecurity", false), ("reloptions", null)]))
            .Answer(Columns(identity))
            .Answer(FakeDatabase.Rows(inventory.Select(r => new[]
                { ("kind", r[0]), ("name", r[1]), ("definition", r[2]) }).ToArray()))
            .Answer(null);
        return store;
    }

    private static async Task<(SchemaDiffReport Report, IReadOnlyList<SchemaObjectStamp> Items)> ObserveAsync(bool baseline)
    {
        var store = new FakeDatabase()
            .Answer(null)
            .Answer(FakeDatabase.Rows([("db", "unit"), ("schema", "public"), ("version", "190000"), ("oid", 1L)]));
        Table(store, 16384L, true,
                ["dependent-external:i", "sequence:public.items_id_seq", "public.items_id_seq:1"],
                ["constraint:p", "items_pkey", "PRIMARY KEY (id)"])
            .Answer(FakeDatabase.Rows([("identity", "public.items_id_seq"), ("baseline", baseline),
                ("policy", baseline ? "d|bigint|1|1|1|9223372036854775807|1|false" : "a|bigint|1|1|1|2|1|true")]))
            .Answer(null);
        Table(store, 16385L, false, ["constraint:p", "plain_items_pkey", "PRIMARY KEY (id)"])
            .Answer(null)
            .Answer(FakeDatabase.Rows([("relkind", "r"), ("nspname", "public"), ("relrowsecurity", false),
                ("oid", 2L), ("relhasrules", false), ("triggers", false), ("incoming", false)]))
            .Answer(FakeDatabase.Rows(
                [("attname", "version"), ("type", "text"), ("nullable", false), ("key", 1), ("default", null),
                    ("generated", false), ("identity", false), ("collation", null)],
                [("attname", "applied_at"), ("type", "timestamp with time zone"), ("nullable", false), ("key", 0),
                    ("default", "now()"), ("generated", false), ("identity", false), ("collation", null)]))
            .Answer(FakeDatabase.Rows([("version", OrmSchema.BaselinePrefix + "unit_sd")]));
        await using var connection = new Connection(store);

        var observation = await Postgres.PostgresProvider.Instance.InspectAsync(connection,
            new SchemaDiffInspection(Target, "postgres:schema-diff-v1"), CancellationToken.None);

        Assert.Equal(0, store.Executed.Count(e => e.Text.Contains("last_value", StringComparison.Ordinal)));
        Assert.Single(store.Executed, e => e.Text.Contains("pg_catalog.pg_sequence", StringComparison.Ordinal));
        return (Diff.Compare(Target, observation),
            observation.Tables.Single(t => t.Name == "items").Facts.DependentObjects.GetKnown());
    }

    [Fact(DisplayName = "AC-120-01 an identity with the baseline's policy keeps its stamp and re-diffs to NoOp")]
    public async Task The_baseline_policy_is_no_change()
    {
        var (report, items) = await ObserveAsync(true);

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Contains(items, s => s.Name == "sequence:public.items_id_seq");
    }

    [Fact(DisplayName = "AC-120-01 an identity with another policy is identity-policy and needs a manual review")]
    public async Task Another_policy_is_manual()
    {
        var (report, items) = await ObserveAsync(false);

        Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
        var change = Assert.Single(report.Changes);
        Assert.Equal("identity-policy", change.Category);
        Assert.Equal(new SchemaObjectRef("items", "id"), change.Object);
        Assert.Contains(items, s => s.Name == "identity-policy:public.items_id_seq");
        Assert.DoesNotContain(items, s => s.Name == "sequence:public.items_id_seq");
    }
}
