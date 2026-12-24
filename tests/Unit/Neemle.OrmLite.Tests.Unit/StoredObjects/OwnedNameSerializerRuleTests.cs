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

    [Theory(DisplayName = "the same wrapper that forwards the planner stays refused")]
    [MemberData(nameof(Ids))]
    public async Task A_wrapper_that_forwards_the_planner_stays_refused(string id)
    {
        var log = new DriverLog();

        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
            new DriverSource("Host=fake", log), Postgres(id, forwardPlanner: true),
            [new DropConstraint("schema_migrations", "pk")]));

        Assert.Equal(0, log.Opens);
    }

    [Theory(DisplayName = "the wrapper is refused a library table change too, and a user trigger on it stays "
        + "droppable")]
    [MemberData(nameof(Ids))]
    public void A_wrapper_holds_the_library_tables_and_leaves_user_objects(string id)
    {
        var wrapper = Postgres(id);

        var refusal = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(new DropConstraint(MigrationRunner.HistoryTable, "pk"), wrapper));
        Assert.Equal((id, LibraryOwnedObjectException.TableKind, MigrationRunner.HistoryTable),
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
            [new DropTrigger("a", "tr_a"), new DropTrigger("b", "tr_b"), new DropConstraint("schema_migrations", "pk")]);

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
            DdlCompiler.Validate(new DropConstraint("schema_migrations", "pk"), byId));
        Assert.Equal(0, byId.SerializersCreated);
    }

    [Theory(DisplayName = "a provider with a serializer of its own and an unregistered id keeps the stated limit")]
    [MemberData(nameof(Ids))]
    public void A_serializer_of_its_own_is_not_refused(string id)
    {
        var own = new Wrapper(
            PostgresProvider.Instance, id,
            serializer: () => new OwnSerializer(PostgresProvider.Instance.CreateSerializer()));

        DdlCompiler.Validate(new DropConstraint("schema_migrations", "pk"), own);
        DdlCompiler.Validate(new DropFunction("tr_audit_fn"), own);
        var compiled = DdlCompiler.Compile(new DropTrigger("orders", "tr_audit"), own).Single();
        Assert.Contains("tr_audit", compiled.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the typed statement executor's suspension still lets a data node through and asks no "
        + "serializer")]
    public void The_suspension_is_kept()
    {
        var wrapper = Postgres("postgres-wrapped");

        var drop = new DropConstraint("schema_migrations", "pk");

        OwnedObjects.Suspended(() => DdlCompiler.Validate(drop, wrapper));

        Assert.Equal(0, wrapper.SerializersCreated);
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(drop, wrapper));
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
