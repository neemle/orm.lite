using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Migrations;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 U4, U6 and U10 on the Unit tier: both data ops are Lossy with no derived inverse (so a migration that holds one
// writes its own Down or is declared Irreversible), a provider that cannot hold a term refuses it before any statement of
// the unit, and each op is one command of the migration's unit under the migration's statement timeout.
public sealed class DataOpClassTests
{
    private static readonly Node Always = new BoolLit(true);

    private static Node Update(Node value) => new UpdateData("t", [new Assignment(new ColumnRef("a"), value)], Always);

    private static readonly Node[] Both = [Update(new IntLit(1)), new DeleteDataWhere("t", Always)];

    [Fact(DisplayName = "ORML-284 AC6 UpdateData and DeleteDataWhere are Lossy and have no inverse")]
    public void Lossy_with_no_inverse()
    {
        foreach (var node in Both)
        {
            Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(node));
            Assert.Null(MigrationOps.Inverse(node));
        }
    }

    [Fact(DisplayName = "ORML-284 AC6 a body holding either op has no derived Down, however many reversible operations stand around it")]
    public void No_derived_down()
    {
        foreach (var node in Both)
        {
            Assert.Null(MigrationOps.DeriveDown([node]));
            Assert.Null(MigrationOps.DeriveDown([new CreateTable("u", [], []), node, new DropIndex("i")]));
        }
    }

    [Fact(DisplayName = "ORML-284 AC6 Audit reports a Reversible declaration with no Down, and nothing for a Down, Irreversible or an add-only body")]
    public void Audit_findings()
    {
        foreach (var node in Both)
        {
            Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit([node], Reversibility.Reversible, false));
            Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit([node], Reversibility.Reversible, true));
            Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit([node], Reversibility.Irreversible, false));
        }
    }

    [Fact(DisplayName = "ORML-284 AC6 reverting a migration with either op and no Down is refused by name before any connection work")]
    public async Task Revert_refuses_without_a_down()
    {
        foreach (var node in Both)
        {
            var log = new UnitLog();
            var contribution = MigrationContribution.Of("0100_a", Reversibility.Reversible, [node]);

            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
                () => MigrationRunner.RevertAsync(new Migrations.UnitSource(log), PostgresProvider.Instance, contribution));

            Assert.Contains("migration 0100_a has no Down", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("none can be derived", refusal.Message, StringComparison.Ordinal);
            Assert.Empty(log.Lines);
        }
    }

    // PostgreSQL as it renders, with the exact decimal and the JSON document taken away.
    private sealed class BareProvider : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => _inner.Capabilities
            .With(Capability.ExactDecimal, Support.None)
            .With(Capability.JsonDocument, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact(DisplayName = "ORML-284 AC8 a decimal or a JSON key read in a SET value or a filter is refused by name on a provider that cannot hold it, before any statement of the unit")]
    public async Task A_provider_without_the_capability_refuses_before_any_statement()
    {
        var key = ColumnValue.JsonKeyValue("doc", new JsonKey("k")).ToNode();
        var decimalFilter = ColumnPredicate.Less(ColumnValue.Column("a"), ColumnValue.Decimal(1.5m)).ToNode();
        var cases = new (Node Node, Capability Capability)[]
        {
            (Update(new DecimalLit(1.5m)), Capability.ExactDecimal),
            (Update(key), Capability.JsonDocument),
            (new UpdateData("t", [new Assignment(new ColumnRef("a"), new IntLit(1))], decimalFilter), Capability.ExactDecimal),
            (new DeleteDataWhere("t", decimalFilter), Capability.ExactDecimal),
        };

        foreach (var (node, capability) in cases)
        {
            var log = new UnitLog();
            var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
                () => MigrationRunner.ApplyAsync(new Migrations.UnitSource(log), new BareProvider(), [node]));

            Assert.Equal(capability, refusal.Capability);
            Assert.Equal("bare", refusal.Provider);
            Assert.Empty(log.Lines);
        }
    }

    [Fact(DisplayName = "ORML-284 AC8 neither op needs a capability of its own: a plain statement runs on a provider without the two")]
    public async Task Neither_op_needs_a_capability()
    {
        var log = new UnitLog();

        await MigrationRunner.ApplyAsync(new Migrations.UnitSource(log), new BareProvider(), Both);

        Assert.Equal(
            ["UPDATE \"t\" SET \"a\" = 1 WHERE true", "DELETE FROM \"t\" WHERE true"],
            log.Commands.Select(c => c.Text));
    }

    [Fact(DisplayName = "ORML-284 AC7 each op is one command of the unit of its migration, under that migration's statement timeout, and its version is recorded in the same transaction")]
    public async Task Each_op_is_one_command_of_the_unit()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Native);
        var options = new MigrationOptions(StatementTimeout: TimeSpan.FromMilliseconds(1500));

        await MigrationRunner.RunAsync(
            new Migrations.UnitSource(log), provider,
            [MigrationContribution.Of("0100_a", Reversibility.Irreversible, Both, options)]);

        var unit = log.UnitOf("0100_a");
        Assert.Equal(
            ["UPDATE \"t\" SET \"a\" = 1 WHERE true", "DELETE FROM \"t\" WHERE true"],
            unit.Select(c => c.Text).Where(t => t.StartsWith("UPDATE", StringComparison.Ordinal) || t.StartsWith("DELETE FROM \"t\"", StringComparison.Ordinal)));
        Assert.All(unit, c => Assert.Equal(2, c.Timeout));
    }

    [Fact(DisplayName = "ORML-284 AC7 a failing data op rolls the unit back and records no version")]
    public async Task A_failing_op_rolls_back()
    {
        var log = new UnitLog().FailOn("DELETE FROM \"t\"", new InvalidOperationException("boom"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.RunAsync(
            new Migrations.UnitSource(log), PostgresProvider.Instance,
            [MigrationContribution.Of("0100_a", Reversibility.Irreversible, Both)]));

        Assert.Contains("ROLLBACK", log.Lines);
        Assert.DoesNotContain("COMMIT", log.Lines.Skip(log.Lines.IndexOf("BEGIN")));
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }
}
