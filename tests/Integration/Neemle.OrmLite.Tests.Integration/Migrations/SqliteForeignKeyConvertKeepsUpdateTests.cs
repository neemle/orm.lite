// Provenance (ORML-278, FULL, round 2): reviewer-authored test source, placed unchanged except this header and the removal of the
// Skip. It FAILED at 4d42e55f for the stated reason (converting a key's delete action reset its ON UPDATE action to NO ACTION);
// the SQLite planner now keeps the key's own update action and the test passes unedited (section 803.8).
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteForeignKeyConvertKeepsUpdateTests
{
    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("parent", t => t.Column("id", ColumnType.Int64, false, true))
            .CreateTable("child", t => t.Column("id", ColumnType.Int64, false, true).Column("parent_id", ColumnType.Int64));
    }

    private sealed class Key : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .AddForeignKeyWithActions("fk_child_parent", "child", "parent_id", "parent", "id", onUpdate: ReferentialAction.Cascade);
    }

    private static readonly MigrationContribution TablesRun =
        MigrationContribution.For<Tables>("0001_tables", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution KeyRun =
        MigrationContribution.For<Key>("0002_key", Reversibility.Reversible, overridesDown: false);

    private static MigrationContribution Converting(string version, Node node) =>
        MigrationContribution.Of(version, Reversibility.Reversible, []) with
        {
            Nodes = target => new MigrationBuilder(target).Add(node).Nodes,
        };

    [Fact(DisplayName = "converting a key's delete action keeps its ON UPDATE action on SQLite")]
    public async Task Converting_a_key_keeps_its_on_update_action()
    {
        using var files = new SqliteFiles();
        var path = files.Path("convert.db");
        var options = new OrmLiteOptions { Provider = "sqlite", Path = path };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);

        var convert = ForeignKeyActionDdl.Up(
            "child", "fk_child_parent", ["parent_id"], "parent", ["id"], "CASCADE", "NO ACTION");

        await MigrationRunner.RunAsync(source, provider, [TablesRun, KeyRun, Converting("0003_convert", convert)]);

        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        var key = Assert.Single(await provider.CreateCatalog(connection).ForeignKeysAsync("child"));
        Assert.Equal(ReferentialAction.Cascade, key.OnDelete);
        Assert.Equal(ReferentialAction.Cascade, key.OnUpdate); // fails on HEAD: actual NoAction
    }
}
