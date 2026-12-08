using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-277 on the Unit tier: what the two drops write on PostgreSQL (the bare text unchanged, IF EXISTS only when asked),
// the refusal by name of a static render of the guarded add, the capability refusals before any statement, and the
// identifier limit and quoting of the new forms.
public sealed class ConstraintGuardRenderingTests
{
    // PostgreSQL as it renders, with one capability taken away and no planner of its own, so the runner's default runs.
    private sealed class WithoutProvider(Capability missing) : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => _inner.Capabilities.With(missing, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private static string Text(Node node) => Assert.Single(DdlCompiler.Compile(node, PostgresProvider.Instance)).Text;

    private static AddForeignKey Guarded(string name = "fk") =>
        new(name, "child", [new ColumnRef("a")], "parent", [new ColumnRef("id")]) { IfNotExists = true };

    [Fact(DisplayName = "the bare DropForeignKey text is byte for byte what it was, and IfExists adds only IF EXISTS")]
    public void Drop_foreign_key_text()
    {
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"fk\"", Text(new DropForeignKey("fk", "child")));
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT IF EXISTS \"fk\"", Text(new DropForeignKey("fk", "child") { IfExists = true }));
    }

    [Fact(DisplayName = "DropConstraint writes the same statement as DropForeignKey, with IF EXISTS only when asked, and never a DO block or a catalogue probe")]
    public void Drop_constraint_text()
    {
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"uq\"", Text(new DropConstraint("child", "uq")));
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT IF EXISTS \"uq\"", Text(new DropConstraint("child", "uq", true)));
        foreach (var node in new Node[] { new DropConstraint("c", "u", true), new DropForeignKey("f", "c") { IfExists = true } })
        {
            var text = Text(node);
            Assert.DoesNotContain("DO ", text, StringComparison.Ordinal);
            Assert.DoesNotContain("pg_constraint", text, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "hostile names are quoted in the drop text")]
    public void Hostile_names_are_quoted()
    {
        Assert.Equal(
            "ALTER TABLE \"a\"\"b\" DROP CONSTRAINT IF EXISTS \"c\"\"; DROP TABLE x; --\"",
            Text(new DropConstraint("a\"b", "c\"; DROP TABLE x; --", true)));
    }

    [Fact(DisplayName = "a static render of the guarded add is refused by name on PostgreSQL and on the standard serializer, and says to run it through MigrationRunner")]
    public void Static_render_is_refused()
    {
        var node = Guarded();

        var postgres = Assert.Throws<NotSupportedException>(() => DdlCompiler.Compile(node, PostgresProvider.Instance));
        var rendered = Assert.Throws<NotSupportedException>(() => DdlCompiler.Render([node], PostgresProvider.Instance));
        var builder = new MigrationBuilder(PostgresProvider.Instance).AddForeignKeyWithActions("fk", "t", "a", "p", "id", ifNotExists: true);
        var built = Assert.Throws<NotSupportedException>(() => builder.Render(PostgresProvider.Instance));

        foreach (var refusal in new[] { postgres, rendered, built })
        {
            Assert.Contains("AddForeignKey", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("MigrationRunner", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Equal(
            "ALTER TABLE \"child\" ADD CONSTRAINT \"fk\" FOREIGN KEY (\"a\") REFERENCES \"parent\" (\"id\")",
            Text(Guarded() with { IfNotExists = false }));
    }

    [Fact(DisplayName = "SQLite does not write DropConstraint itself: it is planned against the live catalogue")]
    public void Sqlite_plans_the_drop()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => DdlCompiler.Compile(new DropConstraint("t", "c"), SqliteProvider.Instance));

        Assert.Contains("DropConstraint", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("MigrationRunner", refusal.Message, StringComparison.Ordinal);
        Assert.True(SqliteDispositions.Of(new DropConstraint("t", "c")) == Disposition.Planned);
        Assert.True(SqliteDispositions.MayRebuild(new DropConstraint("t", "c")));
        Assert.True(SqliteDispositions.MayRebuild(new Script([new DropConstraint("t", "c")])));
    }

    public static TheoryData<string, Capability, Node> Refusals() => new()
    {
        { "AddForeignKey without AlterConstraint", Capability.AlterConstraint, new AddForeignKey("fk", "c", [new ColumnRef("a")], "p", [new ColumnRef("id")]) },
        { "guarded AddForeignKey without AlterConstraint", Capability.AlterConstraint, Guarded() },
        { "DropForeignKey without AlterConstraint", Capability.AlterConstraint, new DropForeignKey("fk", "c") { IfExists = true } },
        { "DropConstraint without AlterConstraint", Capability.AlterConstraint, new DropConstraint("c", "u", true) },
        { "guarded AddForeignKey without CatalogGuard", Capability.CatalogGuard, Guarded() },
    };

    [Theory(DisplayName = "a provider without the capability refuses by name, and applying the operation issues no command")]
    [MemberData(nameof(Refusals))]
    public async Task Refused_before_any_command(string form, Capability missing, Node node)
    {
        var provider = new WithoutProvider(missing);
        var log = new UnitLog();
        await using var source = new UnitSource(log);

        var validate = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(node, provider));
        var apply = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(source, provider, [node]));

        Assert.True(validate.Capability == missing, form);
        Assert.True(apply.Capability == missing, form);
        Assert.Equal(node.Name, apply.Node);
        Assert.Empty(log.Lines);
    }

    [Fact(DisplayName = "CatalogGuard is asked only for the guarded add: the plain add and every drop pass a provider without it")]
    public void Catalog_guard_is_for_the_guarded_add_only()
    {
        var provider = new WithoutProvider(Capability.CatalogGuard);

        DdlCompiler.Validate(Guarded() with { IfNotExists = false }, provider);
        DdlCompiler.Validate(new DropConstraint("c", "u", true), provider);
        DdlCompiler.Validate(new DropForeignKey("fk", "c") { IfExists = true }, provider);
    }

    [Fact(DisplayName = "a constraint name of 64 bytes on the guarded add is refused from validation before any command, and 63 bytes pass")]
    public void Identifier_limit()
    {
        var long_ = new string('k', 64);
        var fits = new string('k', 63);

        var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(Guarded(long_), PostgresProvider.Instance));
        Assert.Equal("constraint", refusal.Kind);
        Assert.Equal(64, refusal.Bytes);
        DdlCompiler.Validate(Guarded(fits), PostgresProvider.Instance);
        Assert.Throws<IdentifierTooLongException>(() => PostgresProvider.Instance.Planner!.Validate([Guarded(long_)]));
    }

    [Fact(DisplayName = "every drop form refuses a constraint name over 63 bytes by name before any command, the bare two-argument DropForeignKey included, and accepts 63")]
    public void Drop_names_are_length_checked()
    {
        var long_ = new string('k', 64);
        var fits = new string('k', 63);

        Assert.Equal("constraint", Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(new DropConstraint("t", long_, true), PostgresProvider.Instance)).Kind);
        Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(new DropConstraint("t", long_), PostgresProvider.Instance));
        Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(new DropForeignKey(long_, "t") { IfExists = true }, PostgresProvider.Instance));
        Assert.Throws<IdentifierTooLongException>(() => PostgresProvider.Instance.Planner!.Validate([new DropConstraint("t", long_, true)]));
        DdlCompiler.Validate(new DropConstraint("t", fits, true), PostgresProvider.Instance);
        DdlCompiler.Validate(new DropForeignKey(fits, "t") { IfExists = true }, PostgresProvider.Instance);
        Assert.Equal("constraint", Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(new DropForeignKey(long_, "t"), PostgresProvider.Instance)).Kind);
        Assert.Throws<IdentifierTooLongException>(() => PostgresProvider.Instance.Planner!.Validate([new DropForeignKey(long_, "t")]));
        Assert.Throws<IdentifierTooLongException>(() => new MigrationBuilder(PostgresProvider.Instance).DropForeignKey(long_, "t").Render(PostgresProvider.Instance));
        DdlCompiler.Validate(new DropForeignKey(fits, "t"), PostgresProvider.Instance);
    }
}
