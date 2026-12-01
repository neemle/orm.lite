// §803 reviewer test of ORML-288 (FULL, round 1), admitted as written; the only edits are this header and the Skip.
// Provenance: item ORML-288, pass FULL, round 1. HELD (§803.8): ORML-407; allow-listed in tests/integration-allowlist.txt.
// Witness: a 64-byte drop name was cut by the server to the 63-byte name of an existing trigger and dropped it.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

public sealed class PostgresStoredObjectsAttackTests
{
    private const string Held = "HELD (§803.8): ORML-407 owes a decision on a drop name longer than the server keeps (Architecture Decision point 8).";

    private sealed class Attack(NpgsqlDataSource source, string database)
        : StoredObjectsScenario(source, PostgresProvider.Instance, () => new NpgsqlConnection(database))
    {
        protected override IReadOnlyList<Node> OwnedDrops { get; } = [];

        protected override IReadOnlyList<string> OwnedTriggers { get; } = [];

        protected override Task CreateTriggerAsync(string table, string trigger) =>
            ExecAsync(
                "CREATE FUNCTION f_long() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$; "
                + $"CREATE TRIGGER \"{trigger}\" AFTER INSERT ON \"{table}\" FOR EACH ROW EXECUTE FUNCTION f_long()");

        protected override string TriggerCountSql(string trigger) =>
            $"SELECT count(*) FROM pg_trigger WHERE tgname = '{trigger}' AND NOT tgisinternal";

        protected override string TableCountSql(string table) =>
            $"SELECT count(*) FROM information_schema.tables WHERE table_name = '{table}'";

        public async Task LongNameAsync()
        {
            await ApplyAsync(Table("t_long"));
            var name = new string('a', 63); // 63 bytes: the longest name PostgreSQL keeps
            await CreateTriggerAsync("t_long", name);

            // 64 bytes, not the same trigger; the server cuts it to the 63-byte name of the trigger above.
            await ApplyAsync(new DropTrigger("t_long", name + "z"));

            Assert.Equal(1L, await TriggersAsync(name));
        }
    }

    [SkippableFact(Skip = Held, DisplayName = "a drop name longer than the server keeps does not drop a shorter trigger it is cut to, on PostgreSQL")]
    public async Task Overlong_name_does_not_drop_a_shorter_trigger()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new Attack(source, database).LongNameAsync();
    }
}
