using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283 across both engines, the part that runs on doubles: a name over the PostgreSQL limit is refused by length on
// PostgreSQL and by capability on SQLite before any connection opens, and the public serializer of each provider refuses a
// comment node that was not lowered. The guarded body on a real SQLite file and on a server, and the bad nodes of the
// builder, are in the Integration tier's CommentBothProvidersTests.
public sealed class CommentBothProvidersTests
{

    [Fact(DisplayName = "a table or column name over the 63 bytes PostgreSQL keeps is refused by length on PostgreSQL, and by capability on SQLite, before any connection opens")]
    public async Task A_long_name_is_refused_by_length_on_postgres_only()
    {
        var node = new SetComment(new string('t', 64), "c", "x");
        await using var unused = new DriverSource("Host=unused");

        var postgres = await Assert.ThrowsAsync<IdentifierTooLongException>(() => MigrationRunner.ApplyAsync(unused, PostgresProvider.Instance, [node]));
        Assert.Equal(0, unused.Log.Created);
        var sqlite = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(unused, SqliteProvider.Instance, [node]));
        Assert.Equal(0, unused.Log.Created);

        Assert.Equal("table", postgres.Kind);
        Assert.Equal(Capability.ObjectComment, sqlite.Capability);
    }

    [Fact(DisplayName = "the public serializer of each provider refuses a comment node that was not lowered, and names it")]
    public void The_serializer_refuses_an_unlowered_node()
    {
        var node = new SetComment("docs", null, "x");

        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var refusal = Assert.Throws<NotSupportedException>(() => provider.CreateSerializer().Serialize(node));

            Assert.Contains("SetComment", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("lowered", refusal.Message, StringComparison.Ordinal);
        }
    }
}
