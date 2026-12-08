using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-278 on a real PostgreSQL: converting a key's delete action rebuilds the key, and the rebuilt key keeps the update
// action it had, whichever of the four it was.
public sealed class PostgresForeignKeyConvertKeepsUpdateTests
{
    private static readonly (string Child, string Key, ReferentialAction Update)[] Keys =
    [
        ("c_no_action", "fk_no_action", ReferentialAction.NoAction),
        ("c_restrict", "fk_restrict", ReferentialAction.Restrict),
        ("c_cascade", "fk_cascade", ReferentialAction.Cascade),
        ("c_set_null", "fk_set_null", ReferentialAction.SetNull),
    ];

    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            b.CreateTable("parent", t => t.Column("id", ColumnType.Int64, false, true));
            foreach (var (child, _, _) in Keys)
                b.CreateTable(child, t => t.Column("id", ColumnType.Int64, false, true).Column("parent_id", ColumnType.Int64));
        }
    }

    private sealed class Declared : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            foreach (var (child, key, update) in Keys)
                b.AddForeignKeyWithActions(key, child, "parent_id", "parent", "id", null, update);
        }
    }

    private static readonly MigrationContribution TablesRun =
        MigrationContribution.For<Tables>("0001_tables", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution KeysRun =
        MigrationContribution.For<Declared>("0002_keys", Reversibility.Reversible, overridesDown: false);

    private static MigrationContribution Converting(string version, Node node) =>
        MigrationContribution.Of(version, Reversibility.Reversible, []) with
        {
            Nodes = target => new MigrationBuilder(target).Add(node).Nodes,
        };

    [SkippableFact(DisplayName = "converting a key's delete action keeps its ON UPDATE action on PostgreSQL, for each of the four actions")]
    public async Task Converting_a_key_keeps_its_on_update_action()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        var provider = PostgresProvider.Instance;
        var converts = Keys
            .Select(k => ForeignKeyActionDdl.Up(k.Child, k.Key, ["parent_id"], "parent", ["id"], "CASCADE", "NO ACTION"))
            .Select((node, i) => Converting("0003_convert_" + i, node))
            .ToArray();

        await MigrationRunner.RunAsync(source, provider, [TablesRun, KeysRun, .. converts]);

        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        foreach (var (child, _, update) in Keys)
        {
            var key = Assert.Single(await provider.CreateCatalog(connection).ForeignKeysAsync(child));
            Assert.Equal(ReferentialAction.Cascade, key.OnDelete);
            Assert.Equal(update, key.OnUpdate);
        }
    }
}
