using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

internal sealed class QaIdOnly(string id) : ISqlProvider
{
    public string Id => id;
    public CapabilitySet Capabilities => CapabilitySet.Everything();
    public ISerializer CreateSerializer() => throw new NotSupportedException();
    public Node Lower(Node tree) => tree;
    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
}

internal sealed class QaWrap(ISqlProvider inner, string? id = null) : ISqlProvider
{
    public string Id => id ?? inner.Id;
    public CapabilitySet Capabilities => inner.Capabilities;
    public ISerializer CreateSerializer() => inner.CreateSerializer();
    public Node Lower(Node tree) => inner.Lower(tree);
    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
}

// Run ONLY this class, alone, so no other test touches the provider types first.
public sealed class QaProbeFreshProcess288
{
    private static string D(Exception? e) => e is null ? "no exception" : e.GetType().Name;

    [Fact]
    public void Registry_before_and_after_touching_the_provider_type()
    {
        var pg = new Node[] { new DropTrigger("t", "row_history_u"), new DropFunction("row_history_capture") };
        var sq = new DropTrigger("orders", "orm_history_orders_u");
        var lines = new List<string>();
        foreach (var n in pg)
            lines.Add("BEFORE touch, id-only 'postgres' provider, " + n.GetType().Name + ": " + D(Record.Exception(() => DdlCompiler.Validate(n, new QaIdOnly("postgres")))));
        lines.Add("BEFORE touch, id-only 'sqlite' provider, DropTrigger: " + D(Record.Exception(() => DdlCompiler.Validate(sq, new QaIdOnly("sqlite")))));
        _ = PostgresProvider.Instance;
        foreach (var n in pg)
            lines.Add("AFTER touching PostgresProvider, id-only 'postgres', " + n.GetType().Name + ": " + D(Record.Exception(() => DdlCompiler.Validate(n, new QaIdOnly("postgres")))));
        lines.Add("AFTER touching PostgresProvider only, id-only 'sqlite': " + D(Record.Exception(() => DdlCompiler.Validate(sq, new QaIdOnly("sqlite")))));
        _ = SqliteProvider.Instance;
        lines.Add("AFTER touching SqliteProvider, id-only 'sqlite': " + D(Record.Exception(() => DdlCompiler.Validate(sq, new QaIdOnly("sqlite")))));
        File.WriteAllLines("/private/tmp/claude-501/qa288/fresh.txt", lines);
    }
}

public sealed class QaProbes288
{
    private static string D(Exception? e) => e is null ? "no exception" : e.GetType().Name;
    private static Node Nested(Node leaf, int depth = 3) { Node n = leaf; for (var i = 0; i < depth; i++) n = new Script(NodeList.Of(new[] { n })); return n; }

    [Fact]
    public void Wrappers_and_ids_and_nested()
    {
        var lines = new List<string>();
        void Case(string label, Action act) => lines.Add(label + ": " + D(Record.Exception(act)));
        var pgw = new QaWrap(PostgresProvider.Instance);
        var sqw = new QaWrap(SqliteProvider.Instance);
        Case("PG wrapper (no Planner) Compile DropTrigger row_history_u", () => _ = DdlCompiler.Compile(new DropTrigger("t", "row_history_u"), pgw));
        Case("PG wrapper Compile DropFunction row_history_capture", () => _ = DdlCompiler.Compile(new DropFunction("row_history_capture"), pgw));
        Case("PG wrapper Render DropTrigger row_history_d", () => _ = DdlCompiler.Render([new DropTrigger("t", "row_history_d")], pgw));
        Case("PG wrapper Compile nested-3 Script DropTrigger row_history_d", () => _ = DdlCompiler.Compile(Nested(new DropTrigger("t", "row_history_d")), pgw));
        Case("PG wrapper Validate nested-3 Script DropFunction", () => DdlCompiler.Validate(Nested(new DropFunction("row_history_capture")), pgw));
        Case("PG wrapper Compile ROW_HISTORY_U (other case, not owned)", () => _ = DdlCompiler.Compile(new DropTrigger("t", "ROW_HISTORY_U"), pgw));
        Case("PG wrapper Compile user trigger", () => _ = DdlCompiler.Compile(new DropTrigger("t", "tr_user"), pgw));
        Case("SQLite wrapper Validate DropTrigger(orders, orm_history_orders_u)", () => DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orders_u"), sqw));
        Case("SQLite wrapper Compile DropTrigger(orders, ORM_HISTORY_ORDERS_D)", () => _ = DdlCompiler.Compile(new DropTrigger("orders", "ORM_HISTORY_ORDERS_D"), sqw));
        Case("SQLite wrapper Compile DropTrigger(orders, tr_user) (static text refused)", () => _ = DdlCompiler.Compile(new DropTrigger("orders", "tr_user"), sqw));
        Case("SQLite wrapper Validate nested-3 DropTrigger owned", () => DdlCompiler.Validate(Nested(new DropTrigger("orders", "orm_history_orders_d")), sqw));
        Case("SQLite real Planner nested-3 owned", () => SqliteProvider.Instance.Planner!.Validate([Nested(new DropTrigger("orders", "orm_history_orders_d"))]));
        Case("PG real Planner nested-3 owned trigger (held ORML-408 case)", () => PostgresProvider.Instance.Planner!.Validate([Nested(new DropTrigger("orders", "row_history_d"))]));
        Case("PG real Planner nested-3 owned function (held ORML-408 case)", () => PostgresProvider.Instance.Planner!.Validate([Nested(new DropFunction("row_history_capture"))]));
        Case("PG wrapper with id 'POSTGRES' owned drop", () => DdlCompiler.Validate(new DropTrigger("t", "row_history_u"), new QaWrap(PostgresProvider.Instance, "POSTGRES")));
        Case("PG wrapper with id 'my-postgres' owned drop (documented: other id has no owned names)", () => DdlCompiler.Validate(new DropTrigger("t", "row_history_u"), new QaWrap(PostgresProvider.Instance, "my-postgres")));
        Case("PG owned name on SQLite provider (row_history_u on sqlite, not owned)", () => DdlCompiler.Validate(new DropTrigger("orders", "row_history_u"), SqliteProvider.Instance));
        Case("SQLite pair name on PG provider (orm_history_orders_u on postgres, not owned)", () => DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orders_u"), PostgresProvider.Instance));
        Case("SQLite ordinal-ignore-case-only siblings: table orders, trigger orm_history_ordérs_u / É", () => DdlCompiler.Validate(new DropTrigger("ordÉrs", "orm_history_ordérs_u"), SqliteProvider.Instance));
        Case("SQLite long-s trigger orm_history_orderſ_u on table orders", () => DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orderſ_u"), SqliteProvider.Instance));
        Case("SQLite Kelvin table: DropTrigger(Kites, orm_history_kites_u)", () => DdlCompiler.Validate(new DropTrigger("Kites", "orm_history_kites_u"), SqliteProvider.Instance));
        Case("SQLite exact stated-table pair with ASCII mixed case on table", () => DdlCompiler.Validate(new DropTrigger("ORDERS", "orm_history_orders_u"), SqliteProvider.Instance));
        Case("SQLite empty trigger name vs pair", () => DdlCompiler.Validate(new DropTrigger("orders", ""), SqliteProvider.Instance));
        File.WriteAllLines("/private/tmp/claude-501/qa288/wrap.txt", lines);
    }

    [Fact]
    public void Parallel_first_touch_never_lets_an_owned_name_through()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 256, new ParallelOptions { MaxDegreeOfParallelism = 32 }, i =>
        {
            try
            {
                if (i % 2 == 0) DdlCompiler.Validate(new DropTrigger("t", "row_history_u"), PostgresProvider.Instance);
                else DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orders_u"), SqliteProvider.Instance);
                failures.Add("no refusal at " + i);
            }
            catch (LibraryOwnedObjectException) { }
        });
        Assert.Empty(failures);
    }
}
