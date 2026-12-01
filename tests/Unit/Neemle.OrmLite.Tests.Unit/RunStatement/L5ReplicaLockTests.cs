// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header. Admitted FAILS of an INTRODUCED
// defect (finding L5): DEV fixes the implementation, never this test, and re-runs it to a pass.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MAJOR | INTRODUCED: typed read roots bypass Query.ForUpdate's primary check.
// Source: src/Runtime/StatementShape.cs:56;
//         src/Runtime/TypedStatements.cs:80.
// Fix: carry a requires-primary effect from every lock in the tree into the
// Node and compiled-Statement execution paths.
public sealed class L5ReplicaLockTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var shape in new[] { "row", "named", "union-named" })
        foreach (var compiled in new[] { false, true })
        foreach (var rows in new[] { false, true })
            yield return new object[] { shape, compiled, rows };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Locks_require_primary_even_below_a_read_root(
        string shape, bool compiled, bool rows)
    {
        ProviderRegistry.Register(Factory.Instance);
        var replica = new StatementDatabase();

        await using var primary = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = Factory.ProviderId,
            ReplicaDataSource = replica.Source()
        });
        var reads = primary.ForReads();

        // Establish the existing query API's policy using the same context.
        Assert.Throws<InvalidOperationException>(() =>
        {
            StatementItem.Query(reads).ForUpdate();
        });

        var named = new NamedLock(
            NamedLockKind.Exclusive, new StringLit("l5-regression"));

        Node tree = shape switch
        {
            "row" => new Select(
                [new ColumnRef("id")],
                new TableRef("statement_items"),
                Lock: new RowLock(RowLockStrength.Update)),

            "named" => new Select([named]),

            // A whole-tree effect check must inspect both UnionAll branches.
            "union-named" => new Select(
                [new Star()],
                new TableRef("d"),
                With: new With([
                    new CommonTable(
                        "d",
                        new UnionAll(
                            new Select([named]),
                            new Select([named])))
                ])),

            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };

        var error = await Record.ExceptionAsync(async () =>
        {
            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, primary.Provider, StatementKind.Read);
                if (rows)
                    await reads.RowsAsync(statement, _ => 0);
                else
                    await reads.ScalarAsync<object?>(statement);
            }
            else
            {
                if (rows)
                    await reads.RowsAsync(tree, _ => 0);
                else
                    await reads.ScalarAsync<object?>(tree);
            }
        });

        Assert.True(
            error is ArgumentException ||
            error is InvalidOperationException &&
            error.Message.Contains(
                "needs the primary database", StringComparison.Ordinal),
            error?.ToString() ?? "The replica accepted a locking read.");

        Assert.Empty(replica.Commands);
        Assert.Equal(0, replica.Opened);
    }

    private sealed class Factory : IProviderFactory
    {
        internal const string ProviderId = "l5-regression-replica";
        internal static readonly Factory Instance = new();

        public string Id => ProviderId;

        public ISqlProvider CreateProvider(OrmLiteOptions options) =>
            PostgresProvider.Instance;

        public DbDataSource CreateDataSource(
            OrmLiteOptions options, DbLaneKind lane) =>
            new StatementDatabase().Source();

        public DbDataSource? CreateReplicaDataSource(OrmLiteOptions options) =>
            options.ReplicaDataSource;
    }
}
