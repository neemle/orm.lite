using System.Data.Common;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-388 (F3 ADR, D2) on the Unit tier, read and not run: a guarded CreateSequence is planned inside the unit as
// one block (absent: create it and record 'ormlite:created:<version>' on it; a sequence: nothing; any other relation:
// refused by name and kind), the derived inverse of that create drops only a sequence that carries its own version's
// marker, a strict create and a drop the caller wrote stay the plain statements, and the runner hands the version of
// the migration to the unit. The engine's behaviour is Integration/Migrations/SecondOpinionSequenceOwnershipTests and
// SequenceOwnershipEngineTests.
public sealed class SequenceOwnershipTests
{
    private static readonly IVersionedMigrationPlanner Planner =
        (IVersionedMigrationPlanner)PostgresProvider.Instance.Planner!;

    private static async Task<List<string>> PlanAsync(string? version, Node operation)
    {
        await using var connection = new UnitConnection(new UnitLog());
        await using var unit = await Planner.BeginUnitAsync(connection, [operation], version, CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new UnitTransaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static async Task<string> BlockAsync(string? version, Node operation) =>
        Assert.Single(await PlanAsync(version, operation));

    private static int At(string text, string part, int from = 0)
    {
        var index = text.IndexOf(part, from, StringComparison.Ordinal);
        Assert.True(index >= 0, "the block holds no '" + part + "' after position " + from + ": " + text);
        return index;
    }

    [Fact(DisplayName = "the inverse of a guarded CreateSequence is a DropSequence that drops only what the "
        + "migration created")]
    public void A_guarded_create_inverts_to_an_owned_drop()
    {
        var inverse = (DropSequence)MigrationOps.Inverse(new CreateSequence("s"))!;

        Assert.True(inverse.OnlyIfCreated);
        Assert.Equal(new DropSequence("s") { OnlyIfCreated = true }, inverse);
        Assert.NotEqual(new DropSequence("s"), inverse);
        Assert.Equal(
            new DropSequence("s") { OnlyIfCreated = true }, MigrationOps.Inverse(new CreateSequence("s", 5, 3, true)));
    }

    [Fact(DisplayName = "the inverse of a strict CreateSequence is the plain drop: a strict create proves the "
        + "sequence was ours")]
    public void A_strict_create_inverts_to_the_plain_drop()
    {
        var inverse = (DropSequence)MigrationOps.Inverse(new CreateSequence("s", 5, 3, false))!;

        Assert.False(inverse.OnlyIfCreated);
        Assert.Equal(new DropSequence("s", true), inverse);
    }

    [Fact(DisplayName = "a DropSequence the caller writes does not carry the flag, and the classes stay as they were")]
    public void A_drop_the_caller_writes_is_unconditional()
    {
        Assert.False(new DropSequence("s").OnlyIfCreated);
        Assert.False(new DropSequence("s", false).OnlyIfCreated);
        var builder = new MigrationBuilder(PostgresProvider.Instance).DropSequence("s");
        var built = builder.Nodes.OfType<DropSequence>().Single();
        Assert.False(built.OnlyIfCreated);
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new CreateSequence("s")));
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new CreateSequence("s", 1, 1, false)));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(new DropSequence("s") { OnlyIfCreated = true }));
    }

    [Fact(DisplayName = "a guarded create plans one block: read the relation of that name, create and mark it when "
        + "absent, nothing for a sequence, refuse any other kind")]
    public async Task A_guarded_create_is_one_block()
    {
        var text = await BlockAsync("0100_seq", new CreateSequence("s", 10, 5));

        var read = At(text, "pg_catalog.pg_class");
        var create = At(text, "CREATE SEQUENCE \"s\" START WITH 10 INCREMENT BY 5", read);
        var marker = At(text, "COMMENT ON SEQUENCE \"s\" IS 'ormlite:created:0100_seq'", create);
        var refuse = At(text, "RAISE EXCEPTION", marker);
        Assert.StartsWith("DO $", text, StringComparison.Ordinal);
        Assert.Contains("pg_catalog.current_schema()", text[read..create], StringComparison.Ordinal);
        Assert.Contains("c.relname = 's'", text[read..create], StringComparison.Ordinal);
        Assert.Contains("which is not a sequence", text[refuse..], StringComparison.Ordinal);
        Assert.DoesNotContain("IF NOT EXISTS", text, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(text, "CREATE SEQUENCE"));
    }

    [Fact(DisplayName = "a unit that has no version writes the marker without one")]
    public async Task A_unit_without_a_version_marks_with_the_bare_prefix()
    {
        var text = await BlockAsync(null, new CreateSequence("s"));

        Assert.Contains("IS 'ormlite:created:'", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a strict create plans the plain statement and a drop the caller wrote plans the plain drop")]
    public async Task Strict_and_unconditional_statements_stay_plain()
    {
        Assert.Equal(
            ["CREATE SEQUENCE \"s\" START WITH 1 INCREMENT BY 1"],
            await PlanAsync("0100_seq", new CreateSequence("s", 1, 1, false)));
        Assert.Equal(["DROP SEQUENCE IF EXISTS \"s\""], await PlanAsync("0100_seq", new DropSequence("s")));
        Assert.Equal(["DROP SEQUENCE \"s\""], await PlanAsync("0100_seq", new DropSequence("s", false)));
    }

    [Fact(DisplayName = "an owned drop plans one block that drops the sequence only when its marker is this "
        + "migration's")]
    public async Task An_owned_drop_is_one_block()
    {
        var text = await BlockAsync("0100_seq", new DropSequence("s") { OnlyIfCreated = true });

        var read = At(text, "pg_catalog.pg_class");
        var marker = At(text, "pg_catalog.obj_description", read);
        var drop = At(text, "DROP SEQUENCE IF EXISTS \"s\"", marker);
        Assert.StartsWith("DO $", text, StringComparison.Ordinal);
        Assert.Contains("= 'ormlite:created:0100_seq'", text[marker..drop], StringComparison.Ordinal);
        Assert.Contains("c.relkind = 'S'", text[read..drop], StringComparison.Ordinal);
        Assert.Contains("pg_catalog.to_regclass('\"s\"')", text[read..drop], StringComparison.Ordinal);
        Assert.DoesNotContain("RAISE", text, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(text, "DROP SEQUENCE"));
    }

    [Theory(DisplayName = "every catalogue relation and function of both blocks is pg_catalog-qualified")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_catalogue_is_qualified(bool drop)
    {
        Node operation = drop ? new DropSequence("s") { OnlyIfCreated = true } : new CreateSequence("s");

        var text = await BlockAsync("0100_seq", operation);

        // The 'pg_class' that obj_description takes is the name of a catalogue as a string, not a relation read.
        Assert.Empty(Regex.Matches(
            text, @"(?<!pg_catalog\.|')\b(pg_class|to_regclass|obj_description|current_schema)\b"));
        Assert.Contains("pg_catalog.pg_class", text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a name with a quote, a percent sign and a dollar tag, and a version with a quote, are "
        + "written as a literal or an identifier, never spliced")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Odd_names_and_versions_are_quoted(bool drop)
    {
        const string name = "s'%\"$sq$";
        Node operation = drop ? new DropSequence(name) { OnlyIfCreated = true } : new CreateSequence(name);

        var text = await BlockAsync("v'1", operation);

        Assert.Contains("'ormlite:created:v''1'", text, StringComparison.Ordinal);
        Assert.Contains("\"s'%\"\"$sq$\"", text, StringComparison.Ordinal);
        var shape = Regex.Match(text, @"\ADO \$([^$]*)\$ (.*) END \$\1\$\z", RegexOptions.Singleline);
        Assert.True(shape.Success, text);
        Assert.DoesNotContain("$" + shape.Groups[1].Value + "$", shape.Groups[2].Value, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the version of a migration reaches its unit: a run marks with it and the revert of that "
        + "migration reads the same marker")]
    public async Task The_runner_hands_the_version_over()
    {
        var log = new UnitLog();
        log.Applied.Add("0100_seq");
        var provider = new SpyProvider(log, Support.Native);
        var migration = MigrationContribution.Of("0100_seq", Reversibility.Reversible, [new CreateSequence("s")]);

        await MigrationRunner.RevertAsync(new UnitSource(log), provider, migration);
        await MigrationRunner.RunAsync(new UnitSource(log), provider, [Migration("0200_other")]);

        var revert = Assert.Single(log.Commands, c => c.Text.Contains("DROP SEQUENCE", StringComparison.Ordinal)).Text;
        Assert.Contains("= 'ormlite:created:0100_seq'", revert, StringComparison.Ordinal);
        var run = Marked(log);
        Assert.Contains("IS 'ormlite:created:0200_other'", run, StringComparison.Ordinal);
    }

    private static string Marked(UnitLog log) =>
        Assert.Single(log.Commands, c => c.Text.Contains("COMMENT ON SEQUENCE", StringComparison.Ordinal)).Text;

    private static MigrationContribution Migration(string version) =>
        MigrationContribution.Of(version, Reversibility.Reversible, [new CreateSequence("t")]);

    [Fact(DisplayName = "an operation that runs without a migration, through ApplyAsync, writes the marker without "
        + "a version")]
    public async Task Apply_has_no_version()
    {
        var log = new UnitLog();

        var provider = new SpyProvider(log, Support.Native);
        await MigrationRunner.ApplyAsync(new UnitSource(log), provider, [new CreateSequence("s")]);

        var run = Marked(log);
        Assert.Contains("IS 'ormlite:created:'", run, StringComparison.Ordinal);
    }

    // PostgreSQL as it renders, with a planner that states no version: it forwards to the real one through the public
    // interface.
    private sealed class PlainPlannerProvider : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public int Begun { get; private set; }

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities;

        public IMigrationPlanner? Planner => new PlainPlanner(this, _inner.Planner!);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            _inner.StampActorAsync(connection, actor, ct);

        private sealed class PlainPlanner(PlainPlannerProvider owner, IMigrationPlanner inner) : IMigrationPlanner
        {
            public void Validate(IReadOnlyList<Node> operations) => inner.Validate(operations);

            public MigrationRunPlan PlanRun(ISqlProvider provider) => inner.PlanRun(provider);

            public ValueTask<IMigrationUnit> BeginUnitAsync(
                DbConnection connection, IReadOnlyList<Node> operations, CancellationToken ct)
            {
                owner.Begun++;
                return inner.BeginUnitAsync(connection, operations, ct);
            }
        }
    }

    [Fact(DisplayName = "a planner that does not state a version is begun the public way, and its unit marks "
        + "without a version")]
    public async Task A_planner_without_a_version_is_begun_the_public_way()
    {
        var log = new UnitLog();
        var provider = new PlainPlannerProvider();
        var migration = MigrationContribution.Of("0100_seq", Reversibility.Reversible, [new CreateSequence("s")]);

        await MigrationRunner.RunAsync(new UnitSource(log), provider, [migration]);

        Assert.Equal(1, provider.Begun);
        var run = Marked(log);
        Assert.Contains("IS 'ormlite:created:'", run, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "outside a unit the nodes are the plain statements: the validate pass and a direct render "
        + "do not read the catalogue")]
    public void Outside_a_unit_the_nodes_are_plain()
    {
        Node[] operations = [new CreateSequence("s"), new DropSequence("s") { OnlyIfCreated = true }];
        PostgresProvider.Instance.Planner!.Validate(operations);

        Assert.Equal(
            ["CREATE SEQUENCE IF NOT EXISTS \"s\" START WITH 1 INCREMENT BY 1", "DROP SEQUENCE IF EXISTS \"s\""],
            DdlCompiler.Render(operations, PostgresProvider.Instance));
    }
}
