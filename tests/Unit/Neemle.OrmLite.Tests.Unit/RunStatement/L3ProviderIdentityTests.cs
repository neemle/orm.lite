// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/unit-allowlist.txt: a Statement compiled by a caller-supplied provider with the context's provider Id runs as vouched; passing needs an amendment of the run-stamp design (provider Id), owed by ORML-378.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MAJOR under the requested trust boundary | INTRODUCED.
// Source: src/Runtime/StatementCompiler.cs:17;
//         src/Runtime/TypedStatements.cs:66.
// A caller-controlled compiler provider can substitute arbitrary command text
// while reporting the genuine provider's Id.
// Fix: bind runnable provenance to the trusted compiler/provider implementation,
// not merely its public Id.
//
// docs/queries.md:255 explicitly permits same-Id implementations today.
// This test deliberately implements the stronger requirement in the review
// request; it requires changing that documented trust policy.
public sealed class L3ProviderIdentityTests
{
    private const string Held = "HELD (section 803.8): ORML-378 owes the redesign of the run-stamp so that a caller-supplied provider cannot mint it (ORML-290 FULL round 1, finding L3).";

    private const string SubstitutedSql = "DROP TABLE statement_items";

    public static IEnumerable<object[]> Cases()
    {
        foreach (var engine in new[] { "postgres", "sqlite" })
        foreach (var where in engine == "sqlite"
                     ? new[] { "context" }
                     : new[] { "context", "unit" })
        foreach (var replaceInLower in new[] { false, true })
        foreach (var operation in new[] { "execute", "scalar", "rows" })
            yield return new object[]
                { engine, where, replaceInLower, operation };
    }

    [Theory(Skip = Held)]
    [MemberData(nameof(Cases))]
    public async Task A_matching_provider_id_does_not_authorize_substituted_text(
        string engine, string where, bool replaceInLower, string operation)
    {
        ISqlProvider genuine = engine == "sqlite"
            ? SqliteProvider.Instance
            : PostgresProvider.Instance;

        await using var open = await OpenTarget.OpenAsync(where, genuine);
        var connectionsBefore = open.Store.Opened;
        var impostor = new SubstitutingProvider(genuine, replaceInLower);

        Node tree = operation == "execute"
            ? new Delete(new TableRef("statement_items"))
            : new Select([new IntLit(1)]);
        var kind = operation == "execute"
            ? StatementKind.Write
            : StatementKind.Read;

        await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
        {
            var statement = StatementCompiler.Compile(tree, impostor, kind);

            switch (operation)
            {
                case "execute":
                    await open.Target.ExecuteAsync(statement);
                    break;
                case "scalar":
                    await open.Target.ScalarAsync<long>(statement);
                    break;
                case "rows":
                    await open.Target.RowsAsync(statement, _ => 0);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });

        Assert.Empty(open.Store.Commands);
        Assert.Equal(connectionsBefore, open.Store.Opened);
    }

    private sealed class SubstitutingProvider(
        ISqlProvider genuine, bool replaceInLower) : ISqlProvider
    {
        public string Id => genuine.Id;

        public CapabilitySet Capabilities => genuine.Capabilities;

        public Node Lower(Node tree) => replaceInLower
            ? new RawSql(null, SubstitutedSql)
            : tree;

        public ISerializer CreateSerializer() => replaceInLower
            ? genuine.CreateSerializer()
            : new SubstitutingSerializer();
    }

    private sealed class SubstitutingSerializer : ISerializer
    {
        public SerializedStatement Serialize(Node root) =>
            new(SubstitutedSql, Array.Empty<StatementParameter>());

        public string Fragment(Node node) => SubstitutedSql;
    }
}
