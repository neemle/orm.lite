// §803 reviewer test of ORML-288 (FULL, round 1), amended through the held-test route by ORML-407.
// Provenance: item ORML-288, pass FULL, round 1.
// Witness: a 64-byte drop name was cut by the server to the 63-byte name of an existing trigger and dropped it.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

public sealed class PostgresStoredObjectsAttackTests
{
    private sealed class Attack(NpgsqlDataSource source, string database)
        : StoredObjectsScenario(source, PostgresProvider.Instance, () => new NpgsqlConnection(database))
    {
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
            var refusal = await Assert.ThrowsAsync<IdentifierTooLongException>(
                () => ApplyAsync(new DropTrigger("t_long", name + "z")));

            Assert.Equal(("trigger", name + "z", 64, 63), (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
            Assert.Equal(1L, await TriggersAsync(name));
        }
    }

    [SkippableFact(DisplayName = "a drop name longer than the server keeps does not drop a shorter trigger it is cut to, on PostgreSQL")]
    public async Task Overlong_name_does_not_drop_a_shorter_trigger()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new Attack(source, database).LongNameAsync();
    }
}
