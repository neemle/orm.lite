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
// No node exists that both shipped rules name with different text (a trigger or function name is one dialect's or the
// other's, and a library table is named with the text the node carries), so first-wins is pinned by the number of
// serializers made: none when the id rule names the node.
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

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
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

    private static MigrationContribution RunOf(Node operation) =>
        MigrationContribution.Of("0001_run", Reversibility.Irreversible, [operation]);

    private static MigrationContribution RevertOf(Node down) => MigrationContribution.Of(
        "0001_revert", Reversibility.Reversible,
        [new CreateTable("scratch", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])],
        down: b => b.Add(down));

    private static string ConnectionString(string dialect) => dialect == Sqlite ? "Data Source=fake" : "Host=fake";

    // The wrapper reports the id of one shipped provider and forwards the serializer of the other. The serializer
    // names what the id rule does not: PostgreSQL's row history objects under the sqlite id, SQLite's history
    // triggers (ASCII case folded) under the postgres id.
    private static readonly (string Id, string Forwarded, Node Drop, string Kind, string Name)[] ForwardedRows =
    [
        (Sqlite, Postgres, new DropTrigger("orders", "row_history_u"), "trigger", "row_history_u"),
        (Sqlite, Postgres, new DropTrigger("orders", "row_history_d", false), "trigger", "row_history_d"),
        (Sqlite, Postgres, new DropFunction("row_history_capture"), "function", "row_history_capture"),
        (Postgres, Sqlite, new DropTrigger("orders", "orm_history_orders_u"), "trigger", "orm_history_orders_u"),
        (Postgres, Sqlite, new DropTrigger("orders", "orm_history_orders_d", false), "trigger", "orm_history_orders_d"),
        (Postgres, Sqlite, new DropTrigger("Orders", "ORM_HISTORY_ORDERS_U"), "trigger", "ORM_HISTORY_ORDERS_U"),
    ];

    public static TheoryData<string, string, Node, string, string> OwnedByTheForwardedSerializer()
    {
        var data = new TheoryData<string, string, Node, string, string>();
        foreach (var row in ForwardedRows) data.Add(row.Id, row.Forwarded, row.Drop, row.Kind, row.Name);
        return data;
    }

    public static TheoryData<string, string, Node> ForwardedNodes()
    {
        var data = new TheoryData<string, string, Node>();
        foreach (var row in ForwardedRows) data.Add(row.Id, row.Forwarded, row.Drop);
        return data;
    }

    // The rows the id rule names itself, on the same two mixed wrappers. A function drop needs the StoredFunction
    // capability, which a wrapper over the SQLite provider does not state, so it has no row under the postgres id.
    public static TheoryData<string, string, Node, string, string> OwnedByTheReportedId() => new()
    {
        { Sqlite, Postgres, new DropTrigger("orders", "orm_history_orders_u"), "trigger", "orm_history_orders_u" },
        { Sqlite, Postgres, new DropTrigger("Orders", "ORM_HISTORY_ORDERS_D"), "trigger", "ORM_HISTORY_ORDERS_D" },
        { Postgres, Sqlite, new DropTrigger("orders", "row_history_u"), "trigger", "row_history_u" },
        { Postgres, Sqlite, new DropTrigger("orders", "row_history_d", false), "trigger", "row_history_d" },
    };

    public static TheoryData<string, string> MixedWrappers() => new() { { Sqlite, Postgres }, { Postgres, Sqlite } };

    [Theory(DisplayName = "a wrapper that reports one shipped id and forwards the other shipped serializer is refused "
        + "the owned names of the serializer, and the refusal carries the id the wrapper reports")]
    [MemberData(nameof(OwnedByTheForwardedSerializer))]
    public void Validate_holds_the_mixed_wrapper_to_both_dialects(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(drop, Over(forwarded, id)));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Theory(DisplayName = "Compile refuses the same names before it renders anything")]
    [MemberData(nameof(OwnedByTheForwardedSerializer))]
    public void Compile_holds_the_mixed_wrapper_to_both_dialects(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Compile(drop, Over(forwarded, id)));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Theory(DisplayName = "through the runner a plannerless mixed wrapper is refused before a connection or a command")]
    [MemberData(nameof(OwnedByTheForwardedSerializer))]
    public async Task The_runner_refuses_a_plannerless_mixed_wrapper(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource(ConnectionString(forwarded), log), Over(forwarded, id), [drop]));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
        Assert.Empty(log.Commands);
    }

    [Theory(DisplayName = "through the runner a mixed wrapper that forwards a planner is held to the names of the id "
        + "it reports and of the serializer it forwards, and the refusal carries the id the wrapper reports")]
    [MemberData(nameof(OwnedByTheForwardedSerializer))]
    public async Task The_runner_refuses_a_mixed_wrapper_with_the_planner(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource(ConnectionString(forwarded), log), Over(forwarded, id, forwardPlanner: true), [drop]));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
        Assert.Empty(log.Commands);
    }

    [Theory(DisplayName = "the same wrapper is refused the names of the id it reports through the runner when it "
        + "forwards the planner, which validates for another provider")]
    [MemberData(nameof(OwnedByTheReportedId))]
    public async Task The_runner_holds_a_planner_wrapper_to_the_reported_id(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource(ConnectionString(forwarded), log), Over(forwarded, id, forwardPlanner: true), [drop]));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
        Assert.Empty(log.Commands);
    }

    [Theory(DisplayName = "a wrapper that reports an unregistered id and forwards a planner is refused with the id it "
        + "reports, not the id of the provider the planner was made for")]
    [InlineData("postgres-wrapped", "postgres", "row_history_u", "trigger")]
    [InlineData("Postgres", "postgres", "row_history_d", "trigger")]
    [InlineData("sqlite-wrapped", "sqlite", "orm_history_orders_u", "trigger")]
    public async Task A_planner_wrapper_with_an_unknown_id_is_refused_under_its_own_id(
        string id, string forwarded, string trigger, string kind)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource(ConnectionString(forwarded), log), Over(forwarded, id, forwardPlanner: true),
            [new DropTrigger("orders", trigger)]));

        Assert.Equal((id, kind, trigger), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
    }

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

    [Theory(DisplayName = "a plannerless provider is validated once, by the statement planner, through ApplyAsync, the "
        + "revert and a run: a node that is both beyond its capabilities and named by its id gets the capability "
        + "refusal, which the runner's hold (only for a provider with a planner) would pre-empt")]
    [InlineData("apply")]
    [InlineData("revert")]
    [InlineData("run")]
    public async Task A_plannerless_provider_is_not_held_before_the_statement_planner(string method)
    {
        var drop = new DropFunction("row_history_capture");
        var provider = Over(Sqlite, Postgres);
        var source = new DriverSource(ConnectionString(Sqlite), new DriverLog());

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => method switch
        {
            "apply" => MigrationRunner.ApplyAsync(source, provider, [drop]),
            "revert" => MigrationRunner.RevertAsync(source, provider, RevertOf(drop)),
            _ => MigrationRunner.RunAsync(source, provider, [RunOf(drop)]),
        });
    }

    [Theory(DisplayName = "a decorator that forwards the planner of the PostgreSQL provider is refused through the "
        + "revert and through a run too, with the planner's provider id for a name only that provider knows")]
    [InlineData("my-wrapper", false)]
    [InlineData("my-wrapper", true)]
    [InlineData(Sqlite, false)]
    [InlineData(Sqlite, true)]
    public async Task A_decorator_that_forwards_a_planner_is_refused_through_the_revert_and_a_run(string id, bool run)
    {
        var log = new DriverLog();
        var drop = new DropTrigger("orders", "row_history_u");
        var decorated = Decorated(Postgres, id, forwardPlanner: true);
        var source = new DriverSource(ConnectionString(Postgres), log);

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => run
            ? MigrationRunner.RunAsync(source, decorated, [RunOf(drop)])
            : MigrationRunner.RevertAsync(source, decorated, RevertOf(drop)));

        Assert.Equal((Postgres, "trigger", "row_history_u"), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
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
            [new DropConstraint("row_history", "pk")]));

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
        var script = new Script([new DropTrigger("a", "tr_a"), new DropTrigger("orders", "orm_history_orders_u")]);
        var source = new DriverSource(ConnectionString(Postgres), log);

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => run
            ? MigrationRunner.RunAsync(
                source, wrapper, [MigrationContribution.Of("0001_script", Reversibility.Irreversible, [script])])
            : MigrationRunner.ApplyAsync(source, wrapper, [script]));

        Assert.Equal((Sqlite, "trigger", "orm_history_orders_u"), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
    }

    [Theory(DisplayName = "the hold walks every operation for a planner wrapper: a later operation named only by the "
        + "reported id is refused with the wrapper's id")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_hold_walks_every_operation_for_a_planner_wrapper(bool run)
    {
        var decorated = Decorated(Postgres, Sqlite, forwardPlanner: true);
        var operations = new Node[] { new DropTable("orders"), new DropTrigger("orders", "orm_history_orders_u") };
        var source = new DriverSource(ConnectionString(Postgres), new DriverLog());

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => run
            ? MigrationRunner.RunAsync(
                source, decorated, [MigrationContribution.Of("0001_two", Reversibility.Irreversible, operations)])
            : MigrationRunner.ApplyAsync(source, decorated, operations));

        Assert.Equal((Sqlite, "trigger", "orm_history_orders_u"), (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Fact(DisplayName = "a run holds every pending migration for a planner wrapper, not only the first: the second "
        + "migration names the trigger")]
    public async Task The_run_holds_every_pending_migration_for_a_planner_wrapper()
    {
        var decorated = Decorated(Postgres, Sqlite, forwardPlanner: true);
        var first = MigrationContribution.Of("0001_first", Reversibility.Irreversible, [new DropTable("orders")]);
        var second = MigrationContribution.Of(
            "0002_second", Reversibility.Irreversible, [new DropTrigger("orders", "orm_history_orders_u")]);
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.RunAsync(
            new DriverSource(ConnectionString(Postgres), log), decorated, [first, second]));

        Assert.Equal((Sqlite, "trigger", "orm_history_orders_u"), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
    }

    [Theory(DisplayName = "the revert holds a planner wrapper to the owned names of the id it reports too")]
    [MemberData(nameof(OwnedByTheForwardedSerializer))]
    public async Task The_revert_refuses_a_mixed_wrapper_with_the_planner(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var log = new DriverLog();
        var contribution = MigrationContribution.Of(
            "0001_revert", Reversibility.Reversible,
            [new CreateTable("scratch", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])],
            down: b => b.Add(drop));

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.RevertAsync(
            new DriverSource(ConnectionString(forwarded), log), Over(forwarded, id, forwardPlanner: true),
            contribution));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
    }

    [Theory(DisplayName = "a run holds a planner wrapper to the owned names of the id it reports before a migration "
        + "statement runs")]
    [MemberData(nameof(OwnedByTheForwardedSerializer))]
    public async Task The_run_refuses_a_mixed_wrapper_with_the_planner(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.RunAsync(
            new DriverSource(ConnectionString(forwarded), log), Over(forwarded, id, forwardPlanner: true),
            [MigrationContribution.Of("0001_run", Reversibility.Irreversible, [drop])]));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
    }

    [Theory(DisplayName = "the id rule is asked first: a node it names is refused and no serializer is made")]
    [MemberData(nameof(OwnedByTheReportedId))]
    public void The_id_rule_wins_and_no_serializer_is_made(
        string id, string forwarded, Node drop, string kind, string name)
    {
        var wrapper = Over(forwarded, id);

        var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(drop, wrapper));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, wrapper.SerializersCreated);
    }

    [Theory(DisplayName = "a node the id rule leaves unnamed makes the serializer, once")]
    [MemberData(nameof(ForwardedNodes))]
    public void The_serializer_is_asked_for_the_node_the_id_rule_leaves_unnamed(string id, string forwarded, Node drop)
    {
        var wrapper = Over(forwarded, id);

        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(drop, wrapper));

        Assert.Equal(1, wrapper.SerializersCreated);
    }

    [Theory(DisplayName = "the serializer is asked once for a Script of several nodes (the Script is the first node "
        + "the id rule leaves unnamed), whoever names a later node")]
    [MemberData(nameof(MixedWrappers))]
    public void The_serializer_is_asked_once_per_operation(string id, string forwarded)
    {
        var byId = id == Sqlite ? "orm_history_orders_u" : "row_history_u";
        var byForwarded = id == Sqlite ? "row_history_d" : "orm_history_orders_d";

        var named = Over(forwarded, id);
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(
            new Script(
                [new DropTrigger("a", "tr_a"), new DropTrigger("b", "tr_b"), new DropTrigger("orders", byForwarded)]),
            named));
        Assert.Equal(1, named.SerializersCreated);

        var idNamedLater = Over(forwarded, id);
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(
            new Script([new DropTrigger("a", "tr_a"), new DropTrigger("orders", byId)]), idNamedLater));
        Assert.Equal(1, idNamedLater.SerializersCreated);

        var unnamed = Over(forwarded, id);
        DdlCompiler.Validate(
            new Script([new DropTrigger("a", "tr_a"), new DropTrigger("b", "tr_b"), new DropTrigger("c", "tr_c")]),
            unnamed);
        Assert.Equal(1, unnamed.SerializersCreated);
    }

    [Theory(DisplayName = "the library tables are refused a constraint drop on a mixed wrapper by either dialect, "
        + "with the id the wrapper reports")]
    [InlineData(Sqlite, Postgres, "row_history")]
    [InlineData(Sqlite, Postgres, "schema_migrations")]
    [InlineData(Sqlite, Postgres, "orm_object_markers")]
    [InlineData(Sqlite, Postgres, "ORM_OBJECT_MARKERS")]
    [InlineData(Postgres, Sqlite, "row_history")]
    [InlineData(Postgres, Sqlite, "schema_migrations")]
    [InlineData(Postgres, Sqlite, "orm_object_markers")]
    [InlineData(Postgres, Sqlite, "ORM_OBJECT_MARKERS")]
    [InlineData(Postgres, Sqlite, "Row_History")]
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
        DdlCompiler.Validate(new DropTrigger("orders", "row_history_x"), wrapper);
        DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orders_x"), wrapper);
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

    [Fact(DisplayName = "the shipped providers keep their own rule and no other")]
    public void The_shipped_providers_are_unchanged()
    {
        var onPostgres = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropTrigger("orders", "row_history_u"), PostgresProvider.Instance));
        Assert.Equal((Postgres, "trigger", "row_history_u"), (onPostgres.Provider, onPostgres.Kind, onPostgres.Name));
        DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orders_u"), PostgresProvider.Instance);

        var onSqlite = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orders_u"), SqliteProvider.Instance));
        Assert.Equal((Sqlite, "trigger", "orm_history_orders_u"), (onSqlite.Provider, onSqlite.Kind, onSqlite.Name));
        DdlCompiler.Validate(new DropTrigger("orders", "row_history_u"), SqliteProvider.Instance);
    }

    [Theory(DisplayName = "a decorator over the serializer is held by the id rule alone: the names of the other "
        + "dialect pass, the names of the id it reports do not")]
    [InlineData(Sqlite, Postgres, "row_history_u", "orm_history_orders_u")]
    [InlineData(Postgres, Sqlite, "orm_history_orders_u", "row_history_u")]
    public void A_decorator_is_held_by_the_id_rule_only(string id, string forwarded, string passes, string refused)
    {
        var decorated = Decorated(forwarded, id);

        DdlCompiler.Validate(new DropTrigger("orders", passes), decorated);
        Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropTrigger("orders", refused), decorated));
    }

    [Theory(DisplayName = "a decorator that reports an unknown id is not refused")]
    [InlineData(Postgres, "row_history_u")]
    [InlineData(Sqlite, "orm_history_orders_u")]
    public void A_decorator_with_an_unknown_id_is_not_refused(string dialect, string trigger)
    {
        var decorated = Decorated(dialect, "unregistered-" + dialect);

        DdlCompiler.Validate(new DropTrigger("orders", trigger), decorated);
        if (dialect == Postgres) DdlCompiler.Validate(new DropFunction("row_history_capture"), decorated);
    }

    [Theory(DisplayName = "a decorator that forwards the planner of a shipped provider is refused through the runner "
        + "by that provider's names under any id, with the id of the provider the planner was made for, while "
        + "validation alone does not refuse it")]
    [InlineData("my-wrapper")]
    [InlineData(Sqlite)]
    public async Task A_decorator_that_forwards_a_planner_is_refused_under_the_planners_id(string id)
    {
        var log = new DriverLog();
        var drop = new DropTrigger("orders", "row_history_u");
        var decorated = Decorated(Postgres, id, forwardPlanner: true);

        DdlCompiler.Validate(drop, decorated);
        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource(ConnectionString(Postgres), log), decorated, [drop]));

        Assert.Equal((Postgres, "trigger", "row_history_u"), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
    }

    [Theory(DisplayName = "a provider whose serializer is null does not throw: the id rule holds what it names and "
        + "nothing else is asked")]
    [InlineData(Sqlite, "row_history_u", "orm_history_orders_u")]
    [InlineData(Postgres, "orm_history_orders_u", "row_history_u")]
    public void A_null_serializer_is_not_asked_for_names(string id, string passes, string refused)
    {
        var nothing = new Wrapper(PostgresProvider.Instance, id, serializer: () => null!);

        DdlCompiler.Validate(new DropTrigger("orders", passes), nothing);
        Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropTrigger("orders", refused), nothing));
    }

    [Fact(DisplayName = "a provider with an unknown id and a null serializer is not refused and does not throw")]
    public void A_null_serializer_with_an_unknown_id_is_not_refused()
    {
        var nothing = new Wrapper(PostgresProvider.Instance, "unregistered", serializer: () => null!);

        DdlCompiler.Validate(new DropTrigger("orders", "row_history_u"), nothing);
        DdlCompiler.Validate(new DropTrigger("orders", "orm_history_orders_u"), nothing);
        DdlCompiler.Validate(new DropFunction("row_history_capture"), nothing);
    }

    [Fact(DisplayName = "the typed statement executor's suspension still lets a data node through and asks no "
        + "serializer of a mixed wrapper")]
    public void The_suspension_is_kept()
    {
        var wrapper = Over(Postgres, Sqlite);
        var drop = new DropTrigger("orders", "row_history_u");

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
            DdlCompiler.Validate(new DropTrigger("orders", "row_history_u"), broken));
        Assert.Equal((Postgres, "row_history_u"), (refusal.Provider, refusal.Name));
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
