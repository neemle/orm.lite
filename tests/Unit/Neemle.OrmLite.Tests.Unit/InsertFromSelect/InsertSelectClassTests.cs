using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Migrations;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

// ORML-285 U4 and U5 on the Unit tier: InsertSelect is Unknown with no derived inverse (it only adds rows and the identity of
// the copied rows is not recorded, so a migration that holds one writes its own Down or is declared Irreversible), a provider
// that cannot hold a term or the conflict refuses before any statement of the unit, and the op is one command of the unit.
public sealed class InsertSelectClassTests
{
    private static Node Insert(Node term, Conflict? conflict = null) =>
        new InsertSelect("t", [new ColumnRef("a")], new Select([term], new TableRef("src", "s")), conflict);

    private static readonly Node Plain = Insert(new ColumnRef("a", new AliasRef("s")));

    [Fact(DisplayName = "ORML-285 AC17 InsertSelect is Unknown and has no inverse, and so is InsertData, which stays on the default arm")]
    public void Unknown_with_no_inverse()
    {
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(Plain));
        Assert.Null(MigrationOps.Inverse(Plain));
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(new InsertData("t", [new ColumnRef("a")], [new DataRow([new IntLit(1)])])));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(new DeleteDataWhere("t", new BoolLit(true))));
    }

    [Fact(DisplayName = "ORML-285 AC17 a body holding an InsertSelect has no derived Down, however many reversible operations stand around it")]
    public void No_derived_down()
    {
        Assert.Null(MigrationOps.DeriveDown([Plain]));
        Assert.Null(MigrationOps.DeriveDown([new CreateTable("u", [], []), Plain, new DropIndex("i")]));
    }

    [Fact(DisplayName = "ORML-285 AC17 Audit reports a Reversible declaration with no Down, and nothing for a Down or an Irreversible declaration")]
    public void Audit_findings()
    {
        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit([Plain], Reversibility.Reversible, false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit([Plain], Reversibility.Reversible, true));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit([Plain], Reversibility.Irreversible, false));
    }

    [Fact(DisplayName = "ORML-285 AC17 reverting a migration with an InsertSelect and no Down is refused by name before any connection work")]
    public async Task Revert_refuses_without_a_down()
    {
        var log = new UnitLog();
        var contribution = MigrationContribution.Of("0100_a", Reversibility.Reversible, [Plain]);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(new Migrations.UnitSource(log), PostgresProvider.Instance, contribution));

        Assert.Contains("migration 0100_a has no Down", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(log.Lines);
    }

    // PostgreSQL as it renders, with the capabilities the test takes away.
    private sealed class Without(params Capability[] gone) : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => gone.Aggregate(_inner.Capabilities, (set, c) => set.With(c, Support.None));

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact(DisplayName = "ORML-285 AC6 a decimal, a JSON key read or a generated uuid in the projection, a decimal in the filter and a conflict clause are each refused by name on a provider that cannot hold them, before any statement of the unit")]
    public async Task A_provider_without_the_capability_refuses_before_any_statement()
    {
        var key = ColumnValue.JsonKeyValue("doc", new JsonKey("k")).ToNode();
        var filter = ColumnPredicate.Less(ColumnValue.Column("a"), ColumnValue.Decimal(1.5m)).ToNode();
        var cases = new (Node Node, Capability Gone)[]
        {
            (Insert(new DecimalLit(1.5m)), Capability.ExactDecimal),
            (Insert(key), Capability.JsonDocument),
            (Insert(new NewUuid()), Capability.GeneratedUuid),
            (Insert(new Coalesce(new ColumnRef("a", new AliasRef("s")), new NewUuid())), Capability.GeneratedUuid),
            (new InsertSelect("t", [new ColumnRef("a")], new Select([new IntLit(1)], new TableRef("src", "s"), new Where([filter]))), Capability.ExactDecimal),
            (new InsertSelect("t", [new ColumnRef("a")], new Select([new IntLit(1)], new TableRef("src", "s"), Joins: [new LeftJoin(new TableRef("o", "o"), filter)])), Capability.ExactDecimal),
            (Insert(new IntLit(1), new Conflict([new ColumnRef("a")])), Capability.Upsert),
        };

        foreach (var (node, gone) in cases)
        {
            var log = new UnitLog();
            var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
                () => MigrationRunner.ApplyAsync(new Migrations.UnitSource(log), new Without(gone), [node]));

            Assert.Equal(gone, refusal.Capability);
            Assert.Equal("bare", refusal.Provider);
            Assert.Empty(log.Lines);
        }
    }

    [Fact(DisplayName = "ORML-285 AC6 a plain InsertSelect needs no capability of its own: it runs on a provider without the four")]
    public async Task A_plain_insert_needs_no_capability()
    {
        var log = new UnitLog();

        await MigrationRunner.ApplyAsync(new Migrations.UnitSource(log), new Without(Capability.ExactDecimal, Capability.JsonDocument, Capability.GeneratedUuid, Capability.Upsert), [Plain]);

        Assert.Equal(["INSERT INTO \"t\" (\"a\") SELECT s.\"a\" FROM \"src\" s"], log.Commands.Select(c => c.Text));
    }

    [Fact(DisplayName = "ORML-285 AC13 both providers hold GeneratedUuid, PostgreSQL Native and SQLite Emulated, and a provider that says None is refused naming it and the node")]
    public void The_two_providers_hold_the_uuid()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.GeneratedUuid));
        Assert.Equal(Support.Emulated, SqliteProvider.Instance.Capabilities.Of(Capability.GeneratedUuid));
        var refusal = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(Insert(new NewUuid()), new Without(Capability.GeneratedUuid)));
        Assert.Equal(Capability.GeneratedUuid, refusal.Capability);
        Assert.Contains("GeneratedUuid", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 AC10 a conflict clause needs Upsert, which both providers hold")]
    public void Both_providers_hold_upsert()
    {
        DdlCompiler.Validate(Insert(new IntLit(1), new Conflict([new ColumnRef("a")])), PostgresProvider.Instance);
        DdlCompiler.Validate(Insert(new IntLit(1), new Conflict([new ColumnRef("a")])), SqliteProvider.Instance);
    }

    [Fact(DisplayName = "ORML-285 AC18 the op is one command of the unit of its migration, under that migration's statement timeout, and its version is recorded in the same transaction")]
    public async Task The_op_is_one_command_of_the_unit()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Native);
        var options = new MigrationOptions(StatementTimeout: TimeSpan.FromMilliseconds(1500));

        await MigrationRunner.RunAsync(
            new Migrations.UnitSource(log), provider,
            [MigrationContribution.Of("0100_a", Reversibility.Irreversible, [Plain, Plain], options)]);

        var unit = log.UnitOf("0100_a");
        Assert.Equal(2, unit.Count(c => c.Text.StartsWith("INSERT INTO \"t\"", StringComparison.Ordinal)));
        Assert.All(unit, c => Assert.Equal(2, c.Timeout));
    }

    [Fact(DisplayName = "ORML-285 AC18 a failing InsertSelect rolls the unit back and records no version")]
    public async Task A_failing_op_rolls_back()
    {
        var log = new UnitLog().FailOn("INSERT INTO \"t\"", new InvalidOperationException("boom"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.RunAsync(
            new Migrations.UnitSource(log), PostgresProvider.Instance,
            [MigrationContribution.Of("0100_a", Reversibility.Irreversible, [Plain])]));

        Assert.Contains("ROLLBACK", log.Lines);
        Assert.DoesNotContain("COMMIT", log.Lines.Skip(log.Lines.IndexOf("BEGIN")));
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }
}
