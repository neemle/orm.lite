// Origin (803 provenance): (ORML-284, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.RunStatement;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284: UpdateData and DeleteDataWhere are data nodes of the typed executor AND migration nodes. The executor
// refuses a name it writes without quotes; the migration compile path computes the same shape and discards it.
public sealed class DataOpMigrationTextGuardTests
{
    private static readonly Node Always = new BoolLit(true);

    private const string Payload = "x; DROP TABLE u";

    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static readonly Func<Node>[] Trees =
    [
        () => new UpdateData("t", [new Assignment(new ColumnRef(Payload, Bare: true), new IntLit(1))], Always),
        () => new DeleteDataWhere("t", new IsNull(new ColumnRef(Payload, Bare: true))),
        () => new UpdateData("t", [new Assignment(new ColumnRef("a", new AliasRef(Payload)), new IntLit(1))], Always),
    ];

    public static TheoryData<string> Providers() => new() { "postgres", "sqlite" };

    [Theory(DisplayName = "ORML-284 a name written without quotes under either node is refused on the migration path, as it is on the executor path")]
    [MemberData(nameof(Providers))]
    public async Task The_migration_path_refuses_what_the_executor_refuses(string provider)
    {
        foreach (var build in Trees)
        {
            var tree = build();

            // Half one passes today: the executor refuses the same tree by name.
            await using var open = await OpenTarget.OpenAsync("context", Provider(provider));
            var executor = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(tree));
            Assert.Contains("is not a plain name", executor.Message, StringComparison.Ordinal);
            Assert.Empty(open.Store.Commands);

            // Half two fails today: the migration path renders the payload outside every quote.
            var migration = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(tree, Provider(provider)));
            Assert.Contains("is not a plain name", migration.Message, StringComparison.Ordinal);
        }
    }
}
