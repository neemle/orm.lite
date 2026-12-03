using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.RunStatement;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 and ORML-285 state that the owned-table refusal guards migrations only: the same node run through ExecuteAsync is not refused.
// The executor path now holds the three set-based data nodes to the identifier limit and to SQLite's a/A rule as a migration does
// (section 803, ORML-162), and this pins that the owned rule is not among what it took over.
public sealed class DataOpExecutorOwnedTests
{
    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    public static TheoryData<string> Providers() => new() { "postgres", "sqlite" };

    [Theory(DisplayName = "ORML-284 a set-based data node of a library table run through ExecuteAsync is not refused as owned, as the docs state")]
    [MemberData(nameof(Providers))]
    public async Task The_executor_does_not_apply_the_owned_rule(string provider)
    {
        Node[] trees =
        [
            new UpdateData("schema_migrations", [new Assignment(new ColumnRef("version"), new StringLit("x"))], new BoolLit(true)),
            new DeleteDataWhere("schema_migrations", new BoolLit(false)),
        ];
        foreach (var tree in trees)
        {
            await using var open = await OpenTarget.OpenAsync("context", Provider(provider));
            open.Store.Answer(1);

            await open.Target.ExecuteAsync(tree);

            Assert.Single(open.Store.Commands);
        }
    }
}
