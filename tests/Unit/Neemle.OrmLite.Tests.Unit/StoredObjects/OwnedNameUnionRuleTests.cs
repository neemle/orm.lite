using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-434 (design D5, version 2, owner decision B1): the owned-name rule of a provider is the UNION of the rule
// registered under the id it reports and the rule of the serializer it forwards. The id rule is asked first; the
// serializer is made lazily, once per Compile or Validate call, and only for the first node the id rule leaves
// unnamed. A wrapper that reports one shipped id and forwards the OTHER shipped serializer is therefore held to the
// owned names of both dialects. The limit the owner accepted stays: a decorator over the serializer, or a null
// serializer, is not asked for names and is held by the id rule alone.
//
// The only objects the shipped rules name are library tables, with the text the node carries, so first-wins is pinned
// by the number of serializers made: none when the id rule names the node.
public sealed class OwnedNameUnionRuleTests
{
    private const string Postgres = "postgres";

    private const string Sqlite = "sqlite";

    // A caller-written provider: forwards the shipped provider's facts, reports its own id, forwards the planner only
    // when asked, and hands out the serializer of the shipped provider unless it is given another. Counts the
    // serializers it hands out.
    private sealed class Wrapper(
        ISqlProvider inner, string id, bool forwardPlanner = false, Func<ISerializer>? serializer = null) : ISqlProvider
    {
        public int SerializersCreated { get; private set; }

        public string Id => id;

        public CapabilitySet Capabilities => inner.Capabilities;

        public IMigrationPlanner? Planner => forwardPlanner ? inner.Planner : null;

        public ISerializer CreateSerializer()
        {
            SerializersCreated++;
            return serializer is null ? inner.CreateSerializer() : serializer();
        }

        public Node Lower(Node tree) => inner.Lower(tree);
    }

    // A serializer of its own: renders through the shipped one and is not a source of owned names.
    private sealed class OwnSerializer(ISerializer inner) : ISerializer
    {
        public SerializedStatement Serialize(Node root) => inner.Serialize(root);

        public string Fragment(Node node) => inner.Fragment(node);
    }

    private static ISqlProvider Shipped(string dialect) =>
        dialect == Sqlite ? SqliteProvider.Instance : PostgresProvider.Instance;

    private static Wrapper Over(string dialect, string id, bool forwardPlanner = false) =>
        new(Shipped(dialect), id, forwardPlanner);

    private static Wrapper Decorated(string dialect, string id, bool forwardPlanner = false) =>
        new(Shipped(dialect), id, forwardPlanner, () => new OwnSerializer(Shipped(dialect).CreateSerializer()));

    private static MigrationContribution RevertOf(Node down) => MigrationContribution.Of(
        "0001_revert", Reversibility.Reversible,
        [new CreateTable("scratch", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])],
        down: b => b.Add(down));

    private static string ConnectionString(string dialect) => dialect == Sqlite ? "Data Source=fake" : "Host=fake";

    public static TheoryData<string, string> MixedWrappers() => new() { { Sqlite, Postgres }, { Postgres, Sqlite } };

    [Fact(DisplayName = "a plannerless provider keeps the argument-first order: a bad argument is named before the "
        + "serializer of a provider that is not ready is asked")]
    public async Task A_plannerless_provider_keeps_the_argument_first_order_through_the_runner()
    {
        var asked = 0;
        var unready = new Wrapper(PostgresProvider.Instance, "unconfigured", serializer: () =>
        {
            asked++;
            throw new NotSupportedException("the serializer needs a schema first.");
        });

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => MigrationRunner.ApplyAsync(
            new DriverSource("Host=fake", new DriverLog()), unready, [new SetComment("docs", null, "")]));

        Assert.Equal("Text", refusal.ParamName);
        Assert.Equal(0, asked);
    }

    [Fact(DisplayName = "the same argument-first order holds through the revert for a plannerless provider, which the "
        + "statement planner validates")]
    public async Task A_plannerless_provider_keeps_the_argument_first_order_through_the_revert()
    {
        var asked = 0;
        var unready = new Wrapper(PostgresProvider.Instance, "unconfigured", serializer: () =>
        {
            asked++;
            throw new NotSupportedException("the serializer needs a schema first.");
        });
        var source = new DriverSource("Host=fake", new DriverLog());
        var bad = new SetComment("docs", null, "");

        var refusal = await Assert.ThrowsAsync<ArgumentException>(
            () => MigrationRunner.RevertAsync(source, unready, RevertOf(bad)));

        Assert.Equal("Text", refusal.ParamName);
        Assert.Equal(0, asked);
    }

    [Theory(DisplayName = "for a name the id the decorator reports also names, the runner's own hold fires first "
        + "and the refusal carries the decorator's id; for another id the planner's provider refuses it")]
    [InlineData(Sqlite, Sqlite)]
    [InlineData("my-wrapper", Postgres)]
    public async Task The_provider_of_a_refusal_depends_on_who_names_the_name(string id, string provider)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource(ConnectionString(Postgres), log), Decorated(Postgres, id, forwardPlanner: true),
            [new DropConstraint("schema_migrations", "pk")]));

        Assert.Equal(provider, refusal.Provider);
        Assert.Equal(0, log.Opens);
    }

    [Theory(DisplayName = "the runner walks a Script: a node inside it that the reported id names is refused for a "
        + "planner wrapper, through ApplyAsync and through a run")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_runner_walks_a_script_for_a_planner_wrapper(bool run)
    {
        var log = new DriverLog();
        var wrapper = Over(Postgres, Sqlite, forwardPlanner: true);
        var script = new Script([new DropTrigger("a", "tr_a"), new DropConstraint("orm_object_markers", "pk")]);
        var source = new DriverSource(ConnectionString(Postgres), log);

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => run
            ? MigrationRunner.RunAsync(
                source, wrapper, [MigrationContribution.Of("0001_script", Reversibility.Irreversible, [script])])
            : MigrationRunner.ApplyAsync(source, wrapper, [script]));

        Assert.Equal(
            (Sqlite, LibraryOwnedObjectException.TableKind, "orm_object_markers"),
            (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
    }

    [Theory(DisplayName = "the hold walks every operation for a planner wrapper: a later operation named only by the "
        + "reported id is refused with the wrapper's id")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_hold_walks_every_operation_for_a_planner_wrapper(bool run)
    {
        var decorated = Decorated(Postgres, Sqlite, forwardPlanner: true);
        var operations = new Node[] { new DropTable("orders"), new DropConstraint("orm_object_markers", "pk") };
        var source = new DriverSource(ConnectionString(Postgres), new DriverLog());

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => run
            ? MigrationRunner.RunAsync(
                source, decorated, [MigrationContribution.Of("0001_two", Reversibility.Irreversible, operations)])
            : MigrationRunner.ApplyAsync(source, decorated, operations));

        Assert.Equal(
            (Sqlite, LibraryOwnedObjectException.TableKind, "orm_object_markers"),
            (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Fact(DisplayName = "a run holds every pending migration for a planner wrapper, not only the first: the second "
        + "migration names the trigger")]
    public async Task The_run_holds_every_pending_migration_for_a_planner_wrapper()
    {
        var decorated = Decorated(Postgres, Sqlite, forwardPlanner: true);
        var first = MigrationContribution.Of("0001_first", Reversibility.Irreversible, [new DropTable("orders")]);
        var second = MigrationContribution.Of(
            "0002_second", Reversibility.Irreversible, [new DropConstraint("orm_object_markers", "pk")]);
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.RunAsync(
            new DriverSource(ConnectionString(Postgres), log), decorated, [first, second]));

        Assert.Equal(
            (Sqlite, LibraryOwnedObjectException.TableKind, "orm_object_markers"),
            (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
    }

    [Theory(DisplayName = "the library tables are refused a constraint drop on a mixed wrapper by either dialect, "
        + "with the id the wrapper reports")]
    [InlineData(Sqlite, Postgres, "schema_migrations")]
    [InlineData(Sqlite, Postgres, "orm_object_markers")]
    [InlineData(Sqlite, Postgres, "ORM_OBJECT_MARKERS")]
    [InlineData(Postgres, Sqlite, "schema_migrations")]
    [InlineData(Postgres, Sqlite, "orm_object_markers")]
    [InlineData(Postgres, Sqlite, "ORM_OBJECT_MARKERS")]
    public void The_library_tables_are_held_on_a_mixed_wrapper(string id, string forwarded, string table)
    {
        var refusal = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropConstraint(table, "pk"), Over(forwarded, id)));

        Assert.Equal(
            (id, LibraryOwnedObjectException.TableKind, table), (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Theory(DisplayName = "a user trigger and a user function stay droppable on a mixed wrapper, and a user table is "
        + "not a library table")]
    [MemberData(nameof(MixedWrappers))]
    public void User_objects_stay_droppable_on_a_mixed_wrapper(string id, string forwarded)
    {
        var wrapper = Over(forwarded, id);

        DdlCompiler.Validate(new DropTrigger("orders", "tr_audit"), wrapper);
        DdlCompiler.Validate(new DropTrigger("orders", "tr_audit_x"), wrapper);
        DdlCompiler.Validate(new DropTrigger("orders", "tr_audit_y"), wrapper);
        // A function needs the StoredFunction capability, which the wrapper has only over the PostgreSQL provider.
        if (forwarded == Postgres) DdlCompiler.Validate(new DropFunction("tr_audit_fn"), wrapper);
        DdlCompiler.Validate(new DropConstraint("orders", "pk"), wrapper);
    }

    [Fact(DisplayName = "a user trigger and a user function on the PostgreSQL serializer still render on a mixed "
        + "wrapper")]
    public void A_user_trigger_still_renders_on_a_mixed_wrapper()
    {
        var wrapper = Over(Postgres, Sqlite);

        Assert.Contains(
            "DROP TRIGGER", DdlCompiler.Compile(new DropTrigger("orders", "tr_audit"), wrapper).Single().Text,
            StringComparison.Ordinal);
        Assert.Contains(
            "DROP FUNCTION", DdlCompiler.Compile(new DropFunction("tr_audit_fn"), wrapper).Single().Text,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the typed statement executor's suspension still lets a data node through and asks no "
        + "serializer of a mixed wrapper")]
    public void The_suspension_is_kept()
    {
        var wrapper = Over(Postgres, Sqlite);
        var drop = new DropConstraint("schema_migrations", "pk");

        OwnedObjects.Suspended(() => DdlCompiler.Validate(drop, wrapper));

        Assert.Equal(0, wrapper.SerializersCreated);
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(drop, wrapper));
    }

    [Fact(DisplayName = "a serializer that cannot be made for a shipped id is not swallowed for a node the id rule "
        + "does not name, and is never asked for a node it names")]
    public async Task A_throwing_serializer_on_a_shipped_id_is_not_swallowed()
    {
        var asked = 0;
        var broken = new Wrapper(PostgresProvider.Instance, Postgres, serializer: () =>
        {
            asked++;
            throw new InvalidOperationException("no serializer");
        });

        var refusal = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropConstraint("schema_migrations", "pk"), broken));
        Assert.Equal((Postgres, "schema_migrations"), (refusal.Provider, refusal.Name));
        Assert.Equal(0, asked);

        var log = new DriverLog();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.ApplyAsync(
            new DriverSource("Host=fake", log), broken, [new DropTrigger("orders", "tr_user")]));

        Assert.Equal("no serializer", failure.Message);
        Assert.Equal(1, asked);
        Assert.Equal(0, log.Opens);
        Assert.Empty(log.Commands);
    }
}
