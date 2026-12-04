using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283 across both engines: one migration written once and guarded by the capability runs on both, a node that is bad
// in itself is refused identically on both, and the serializer alone never writes a comment node.
public sealed class CommentBothProvidersTests
{

    [Fact(DisplayName = "a table or column name over the 63 bytes PostgreSQL keeps is refused by length on PostgreSQL, and by capability on SQLite, before any connection opens")]
    public async Task A_long_name_is_refused_by_length_on_postgres_only()
    {
        var node = new SetComment(new string('t', 64), "c", "x");
        await using var unused = new NpgsqlDataSourceBuilder("Host=unused").Build();

        var postgres = await Assert.ThrowsAsync<IdentifierTooLongException>(() => MigrationRunner.ApplyAsync(unused, PostgresProvider.Instance, [node]));
        var sqlite = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(unused, SqliteProvider.Instance, [node]));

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
