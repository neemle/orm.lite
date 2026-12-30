using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Behaviour;

public sealed class CapabilityRosterTests
{
    [Fact(DisplayName = "every capability has exactly one behaviour-or-refusal test in the shared suite, named after the capability, so a provider that declares None is held to the refusal and one that declares a level is held to the behaviour")]
    public void Every_capability_has_a_test()
    {
        var tests = SuiteMethods().Where(n => n.StartsWith("Capability_", StringComparison.Ordinal)).ToList();

        foreach (var capability in Enum.GetValues<Capability>())
            Assert.Single(tests, "Capability_" + capability);
        Assert.Equal(Enum.GetValues<Capability>().Length, tests.Count);
    }

    [Fact(DisplayName = "each provider declares a level for every capability, and the declared levels are the documented ones")]
    public void Providers_declare_every_capability()
    {
        var sqlite = Sqlite.SqliteProvider.Instance.Capabilities;
        var postgres = Postgres.PostgresProvider.Instance.Capabilities;

        Assert.Equal(
            [Capability.Checkpoint, Capability.IntegrityCheck, Capability.TypedJsonKeyIndex],
            Enum.GetValues<Capability>().Where(c => postgres.Of(c) == Support.None));
        Assert.All(
            Enum.GetValues<Capability>().Where(c => postgres.Of(c) != Support.None),
            c => Assert.Equal(Support.Native, postgres.Of(c)));
        Assert.Equal(
            [Capability.SessionLock, Capability.IndexNullsOrdering, Capability.RowLockWait,
                Capability.MaterializedView, Capability.ObjectComment, Capability.StoredFunction, Capability.InvertedIndex, Capability.OnlineIndex],
            Enum.GetValues<Capability>().Where(c => sqlite.Of(c) == Support.None));
        Assert.Equal(
            [Capability.AlterConstraint, Capability.ObjectMarker, Capability.ArrayParameter, Capability.RowLock, Capability.KeyPreservingRowLock, Capability.JsonDocument, Capability.IntervalArithmetic, Capability.NamedLock, Capability.CatalogGuard, Capability.ExactDecimal, Capability.MigrationTimeouts, Capability.Sequence, Capability.TypedJsonKeyIndex, Capability.AlterColumn, Capability.GeneratedUuid],
            Enum.GetValues<Capability>().Where(c => sqlite.Of(c) == Support.Emulated));
        Assert.All(
            Enum.GetValues<Capability>().Where(c => sqlite.Of(c) == Support.Native),
            c => Assert.Contains(c, new[] { Capability.PartialIndex, Capability.NullSafeEquality, Capability.AggregateFilter, Capability.Upsert, Capability.Returning, Capability.IndexCollation, Capability.IndexExpression, Capability.CommonTableExpression, Capability.Checkpoint, Capability.Vacuum, Capability.Analyze, Capability.Reindex, Capability.IntegrityCheck, Capability.TransactionIsolation, Capability.ExclusiveMaintenance }));
    }

    private static IEnumerable<string> SuiteMethods()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Root, "tests/Integration/Neemle.OrmLite.Tests.Integration/Behaviour/BehaviourSuite.cs"));
        var suite = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "BehaviourSuite");
        return suite.Members.OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(t => t.IsKind(SyntaxKind.PublicKeyword)))
            .Select(m => m.Identifier.ValueText);
    }
}
