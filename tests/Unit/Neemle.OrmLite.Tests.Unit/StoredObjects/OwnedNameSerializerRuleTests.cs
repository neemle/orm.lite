using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-434 (design D5 of the F10 Architecture Decision) on the Unit tier: the owned-name rule follows the serializer
// as well as the provider id. A wrapper of a shipped provider that forwards its serializer is held to the shipped
// names whatever id it reports and whether or not it forwards a planner; a provider with a serializer of its own and
// an unregistered id keeps the documented limit. The rule is resolved once per operation, not once per node.
public sealed class OwnedNameSerializerRuleTests
{
    // A caller-written provider: forwards the shipped provider's facts, reports its own id, and forwards the planner
    // and the serializer only when asked. Counts the serializers it hands out.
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

    private static Wrapper Postgres(string id, bool forwardPlanner = false) =>
        new(PostgresProvider.Instance, id, forwardPlanner);

    private static Wrapper Sqlite(string id) => new(SqliteProvider.Instance, id);

    public static TheoryData<string> Ids() => new() { "postgres-wrapped", "Postgres", "postgres ", "" };

    public static TheoryData<string, Node, string, string> History() => new()
    {
        { "postgres-wrapped", new DropTrigger("orders", "row_history_u"), "trigger", "row_history_u" },
        { "postgres-wrapped", new DropTrigger("orders", "row_history_d", false), "trigger", "row_history_d" },
        { "postgres-wrapped", new DropFunction("row_history_capture"), "function", "row_history_capture" },
        { "Postgres", new DropTrigger("orders", "row_history_u"), "trigger", "row_history_u" },
        { "Postgres", new DropTrigger("orders", "row_history_d"), "trigger", "row_history_d" },
        { "Postgres", new DropFunction("row_history_capture"), "function", "row_history_capture" },
        { "postgres ", new DropTrigger("orders", "row_history_u"), "trigger", "row_history_u" },
        { "postgres ", new DropTrigger("orders", "row_history_d"), "trigger", "row_history_d" },
        { "postgres ", new DropFunction("row_history_capture"), "function", "row_history_capture" },
    };

    [Theory(DisplayName = "a plannerless wrapper of the PostgreSQL provider is refused a history trigger or function "
        + "drop whatever id it reports, before a connection")]
    [MemberData(nameof(History))]
    public async Task A_plannerless_wrapper_is_refused_through_the_runner(
        string id, Node drop, string kind, string name)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() =>
            MigrationRunner.ApplyAsync(new DriverSource("Host=fake", log), Postgres(id), [drop]));

        Assert.Equal((id, kind, name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
        Assert.Empty(log.Commands);
    }

    [Theory(DisplayName = "the same wrapper that forwards the planner stays refused")]
    [MemberData(nameof(Ids))]
    public async Task A_wrapper_that_forwards_the_planner_stays_refused(string id)
    {
        var log = new DriverLog();

        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource("Host=fake", log), Postgres(id, forwardPlanner: true),
            [new DropTrigger("orders", "row_history_u")]));

        Assert.Equal(0, log.Opens);
    }

    [Theory(DisplayName = "the wrapper is refused a library table change too, and a user trigger on it stays "
        + "droppable")]
    [MemberData(nameof(Ids))]
    public void A_wrapper_holds_the_library_tables_and_leaves_user_objects(string id)
    {
        var wrapper = Postgres(id);

        var refusal = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropConstraint(RowHistoryDdl.TableName, "pk"), wrapper));
        Assert.Equal((id, LibraryOwnedObjectException.TableKind, RowHistoryDdl.TableName),
            (refusal.Provider, refusal.Kind, refusal.Name));

        DdlCompiler.Validate(new DropTrigger("orders", "tr_audit"), wrapper);
        DdlCompiler.Validate(new DropFunction("tr_audit_fn"), wrapper);
        var compiled = DdlCompiler.Compile(new DropTrigger("orders", "tr_audit"), wrapper).Single();
        Assert.Contains("DROP TRIGGER", compiled.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an owned name inside a Script is refused for the wrapper, and the serializer is asked once "
        + "for the whole operation")]
    public void The_rule_is_resolved_once_per_operation()
    {
        var wrapper = Postgres("postgres-wrapped");
        var script = new Script(
            [new DropTrigger("a", "tr_a"), new DropTrigger("b", "tr_b"), new DropTrigger("c", "row_history_d")]);

        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(script, wrapper));
        Assert.Equal(1, wrapper.SerializersCreated);

        wrapper = Postgres("postgres-wrapped");
        DdlCompiler.Validate(
            new Script([new DropTrigger("a", "tr_a"), new DropTrigger("b", "tr_b"), new DropTrigger("c", "tr_c")]),
            wrapper);
        Assert.Equal(1, wrapper.SerializersCreated);
    }

    [Fact(DisplayName = "Compile names a bad argument before it asks the serializer of a provider that is not ready, "
        + "and asks it once for a good node")]
    public void Compile_names_the_argument_before_the_serializer()
    {
        var asked = 0;
        var unready = new Wrapper(PostgresProvider.Instance, "unconfigured", serializer: () =>
        {
            asked++;
            throw new NotSupportedException("the serializer needs a schema first.");
        });

        var refusal = Assert.Throws<ArgumentException>(() =>
            DdlCompiler.Compile(new SetComment("docs", null, ""), unready));

        Assert.Equal("Text", refusal.ParamName);
        Assert.Equal(0, asked);
        Assert.Throws<NotSupportedException>(() => DdlCompiler.Compile(new DropTrigger("orders", "tr_user"), unready));
        Assert.Equal(1, asked);
    }

    [Fact(DisplayName = "a provider that carries the shipped id is held by the id rule and no serializer is made "
        + "for it")]
    public void The_id_rule_comes_first()
    {
        var byId = Postgres("postgres");

        Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropTrigger("orders", "row_history_u"), byId));
        Assert.Equal(0, byId.SerializersCreated);
    }

    [Theory(DisplayName = "a provider with a serializer of its own and an unregistered id keeps the stated limit")]
    [MemberData(nameof(Ids))]
    public void A_serializer_of_its_own_is_not_refused(string id)
    {
        var own = new Wrapper(
            PostgresProvider.Instance, id,
            serializer: () => new OwnSerializer(PostgresProvider.Instance.CreateSerializer()));

        DdlCompiler.Validate(new DropTrigger("orders", "row_history_u"), own);
        DdlCompiler.Validate(new DropFunction("row_history_capture"), own);
        var compiled = DdlCompiler.Compile(new DropTrigger("orders", "row_history_u"), own).Single();
        Assert.Contains("row_history_u", compiled.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the typed statement executor's suspension still lets a data node through and asks no "
        + "serializer")]
    public void The_suspension_is_kept()
    {
        var wrapper = Postgres("postgres-wrapped");

        var drop = new DropTrigger("orders", "row_history_u");

        OwnedObjects.Suspended(() => DdlCompiler.Validate(drop, wrapper));

        Assert.Equal(0, wrapper.SerializersCreated);
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(drop, wrapper));
    }

    [Theory(DisplayName = "a plannerless wrapper of the SQLite provider is refused a history trigger of the stated "
        + "table by name, before a connection")]
    [InlineData("orm_history_orders_u")]
    [InlineData("ORM_HISTORY_ORDERS_D")]
    public async Task A_sqlite_wrapper_is_refused_by_name(string trigger)
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource("Data Source=fake", log), Sqlite("sqlite-wrapped"),
            [new DropTrigger("orders", trigger)]));

        Assert.Equal(("sqlite-wrapped", "trigger", trigger), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(0, log.Opens);
    }

    [Fact(DisplayName = "a user trigger on the SQLite wrapper still fails closed: it has no static text, so no "
        + "statement is made for it")]
    public void A_sqlite_wrapper_still_fails_closed_for_a_user_trigger()
    {
        var wrapper = Sqlite("sqlite-wrapped");

        DdlCompiler.Validate(new DropTrigger("orders", "tr_user"), wrapper);
        Assert.Throws<NotSupportedException>(() =>
            DdlCompiler.Compile(new DropTrigger("orders", "tr_user"), wrapper));
    }

    [Theory(DisplayName = "the shipped serializers expose no new public member: the source of owned names is "
        + "explicit and internal")]
    [InlineData(typeof(PostgresSerializer))]
    [InlineData(typeof(SqliteSerializer))]
    public void The_source_of_owned_names_adds_no_public_surface(Type serializer)
    {
        Assert.DoesNotContain(
            serializer.GetMembers(), member => member.Name.Contains("OwnedName", StringComparison.Ordinal));
        Assert.DoesNotContain(serializer.GetInterfaces(), type => type.IsPublic && type.Name == "IOwnedNameSource");
        Assert.False(typeof(IOwnedNameSource).IsPublic);
        Assert.Contains(typeof(IOwnedNameSource), serializer.GetInterfaces());
    }
}
